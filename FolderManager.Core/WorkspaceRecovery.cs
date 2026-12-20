using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FolderManager.Data;
using FolderManager.Domain;

namespace FolderManager.Core;

public sealed partial class Workspace
{
    /// <summary>
    /// Lists missing records in hierarchy order, optionally checking all tracked paths first.
    /// </summary>
    public IReadOnlyList<WorkspaceItem> MissingItems(bool reconcile = false)
    {
        using var metadata = store.Open();
        if (reconcile)
        {
            foreach (var item in metadata.NativeItems().Select(ToWorkspaceItem))
            {
                bool missing = IsMissing(item, item.Path!);
                if (missing != item.Missing)
                {
                    metadata.SetMissing(item.Id!, missing ? Now() : null);
                }
            }
        }

        return metadata.MissingItems().Select(ToWorkspaceItem).ToList();
    }

    /// <summary>
    /// Builds a tree of missing records with nested items grouped beneath their nearest missing ancestor folder.
    /// </summary>
    /// <param name="reconcile">When true, checks all tracked paths on disk before building the tree.</param>
    public IReadOnlyList<MissingItemNode> MissingItemTree(bool reconcile = false) =>
        MissingItemNode.BuildTree(MissingItems(reconcile));

    /// <summary>
    /// Counts only top-level missing records whose ancestors are not also missing.
    /// </summary>
    /// <param name="reconcile">When true, checks all tracked paths on disk before counting.</param>
    public int TopLevelMissingCount(bool reconcile = false) =>
        MissingItemNode.CountTopLevel(MissingItems(reconcile));

    /// <summary>
    /// Reconciles and prunes metadata at most once per day across instances.
    /// </summary>
    public void Maintain()
    {
        int today = Today;
        using (var scan = store.Open(write: true))
        {
            if (!scan.AdvanceState("last_scan", today))
            {
                return;
            }

            scan.Commit();
        }

        var missing = MissingItems(reconcile: true);
        foreach (var item in missing.Where(item => !item.IsFile).Take(4))
        {
            if (Find(item.Id) is { Missing: true } current &&
                Search(current, idsOnly: true) is { Identified: true } match)
            {
                Recover(current, match.Path);
            }
        }

        using var metadata = store.Open(write: true);
        long cutoff = DateTimeOffset.UtcNow.AddDays(-Math.Min(36500, Settings.MissingDays))
            .ToUnixTimeSeconds();
        metadata.PruneUsage(today - UsageScoring.RetentionDays);
        var expired = metadata.ExpiredItems(cutoff, Settings.MissingLimit);

        foreach (var item in metadata.MissingItems().Where(row => expired.Contains(row.Item.Id)))
        {
            // Only remove this record and its virtual contents; descendants have their own retention window.
            if (item.Item.Path is { } path)
            {
                foreach (var child in metadata.Children(path).Where(row => row.Item.Path is null))
                {
                    RemoveTree(metadata, child.Item.Id);
                }
            }

            metadata.DeleteItems([item.Item.Id]);
        }

        metadata.Commit();
    }

    /// <summary>
    /// Relinks a selected missing record to an exact replacement supplied by the user.
    /// </summary>
    public void Recover(WorkspaceItem item, string newPath)
    {
        newPath = Location.Parse(newPath).Path ?? throw new ArgumentException("Enter a filesystem path.");
        if (item.Path is null || (item.IsFile ? !File.Exists(newPath) : !Directory.Exists(newPath)))
        {
            throw new IOException("The replacement must exist and have the same type as the missing item.");
        }

        using var metadata = store.Open(write: true);
        string? current = item.Id is { } id ? metadata.Find(id)?.Item.Path : null;
        if (!string.Equals(current, item.Path, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("This record was already changed. Refresh the recovery list and try again.");
        }

        RebaseMetadata(metadata, item.Path, newPath);
        metadata.Commit();
        MissingItems(reconcile: true);
    }

    /// <summary>
    /// Finds nearby ID matches first, then similar folder contents for user confirmation.
    /// </summary>
    public (string Path, bool Identified)? Search(WorkspaceItem item, CancellationToken cancellation = default,
        bool idsOnly = false)
    {
        if (item.IsFile || item.Path is null)
        {
            return null;
        }

        using var metadata = store.Open();
        string? fingerprint = !idsOnly && item.Id is { } id ? metadata.Find(id)?.Item.Fingerprint : null;
        var queue = new Queue<string>();
        string? parent = Path.GetDirectoryName(item.Path);
        while (parent is not null && !Directory.Exists(parent))
        {
            parent = Path.GetDirectoryName(parent);
        }

        if (parent is null)
        {
            return null;
        }

        queue.Enqueue(parent);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? similar = null;
        double bestScore = 0.6;
        int remaining = Settings.SearchLimit;
        while (queue.TryDequeue(out var candidate) && remaining > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!seen.Add(candidate))
            {
                continue;
            }

            remaining--;
            if (ReadSidecar(candidate) == item.Id)
            {
                return (candidate, true);
            }

            if (fingerprint is not null && Fingerprint(candidate) is { } observed)
            {
                double score = CompareFingerprints(fingerprint, observed);
                if (score > bestScore && metadata.FindPath(candidate) is null)
                {
                    bestScore = score;
                    similar = candidate;
                }
            }

            if (Path.GetDirectoryName(candidate) is { } higher && !seen.Contains(higher))
            {
                queue.Enqueue(higher);
            }

            try
            {
                var options = new EnumerationOptions
                {
                    IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint
                };
                int available = Math.Max(0, remaining - queue.Count);
                foreach (var child in Directory.EnumerateDirectories(candidate, "*", options).Take(available))
                {
                    if (!NativePaths.Name(child).Equals(NativePaths.SidecarDirectory, StringComparison.OrdinalIgnoreCase))
                    {
                        queue.Enqueue(child);
                    }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // A candidate may disappear or become inaccessible during the search.
            }
        }

        return similar is null ? null : (similar, false);
    }

    /// <summary>
    /// Forgets a missing hierarchy without touching the filesystem.
    /// </summary>
    public void Forget(WorkspaceItem item)
    {
        using var metadata = store.Open(write: true);
        RemoveTree(metadata, item.Id!);
        metadata.Commit();
    }

    private void RecoverBySidecar(string folder)
    {
        if (ReadSidecar(folder) is { } id && Find(id) is { Path: { } previous, Kind: ItemKind.Folder } item &&
            !previous.Equals(folder, StringComparison.OrdinalIgnoreCase) && !Directory.Exists(previous))
        {
            try
            {
                Recover(item, folder);
            }
            catch (IOException) when (Find(id)?.Path?.Equals(folder, StringComparison.OrdinalIgnoreCase) == true)
            {
                // Another pane or instance reconnected the same folder while this pane was loading.
            }
        }
    }

    private static bool IsMissing(WorkspaceItem item, string path)
    {
        try
        {
            return File.GetAttributes(path).HasFlag(FileAttributes.Directory) == item.IsFile;
        }
        catch (FileNotFoundException)
        {
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            // A temporarily disconnected disk or network share is not evidence of deletion.
            return Directory.Exists(Path.GetPathRoot(path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return item.Missing;
        }
    }

    private static string? Fingerprint(string path)
    {
        try
        {
            var entries = new DirectoryInfo(path).EnumerateFileSystemInfos()
                .Where(item => !item.Name.Equals(NativePaths.SidecarDirectory, StringComparison.OrdinalIgnoreCase))
                .Take(1025).Select(item => (item is DirectoryInfo ? "D:" : "F:") + item.Name.ToUpperInvariant())
                .Order(StringComparer.Ordinal).ToArray();
            if (entries.Length is 0 or > 1024)
            {
                return null;
            }

            var exact = Hash(string.Join('\n', entries));
            return exact + ":" + string.Join(',', entries.Select(entry => Hash(entry)[..16]));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static double CompareFingerprints(string stored, string current)
    {
        var first = stored.Split(':', 2);
        var second = current.Split(':', 2);
        if (first[0] == second[0])
        {
            return 1;
        }

        if (first.Length != 2 || second.Length != 2)
        {
            return 0;
        }

        var expected = first[1].Split(',');
        var observed = second[1].Split(',');
        int shared = expected.Intersect(observed, StringComparer.Ordinal).Count();
        return (double)shared / (expected.Length + observed.Length - shared);
    }

    private static string SidecarPath(string path) => Path.Combine(path, NativePaths.SidecarDirectory, "id.json");

    private static string? ReadSidecar(string path)
    {
        try
        {
            var file = new FileInfo(SidecarPath(path));
            if (!file.Exists || file.Length > 4096)
            {
                return null;
            }

            using var json = JsonDocument.Parse(File.ReadAllText(file.FullName));
            return json.RootElement.ValueKind == JsonValueKind.Object &&
                json.RootElement.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                ? id.GetString() : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static void WriteSidecar(string path, string id)
    {
        try
        {
            string file = SidecarPath(path);
            if (File.Exists(file))
            {
                return;
            }

            var directory = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            directory.Attributes |= FileAttributes.Hidden;
            using var stream = File.Open(file, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            JsonSerializer.Serialize(stream, new { id });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Read-only locations can still be tracked in SQLite.
        }
    }
}
