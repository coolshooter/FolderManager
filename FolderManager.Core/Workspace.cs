using FolderManager.Data;
using FolderManager.Domain;

namespace FolderManager.Core;

/// <summary>
/// Combines live filesystem entries with stored organization and usage data.
/// </summary>
public sealed partial class Workspace(MetadataStore store, AppSettings settings)
{
    private static int Today => DateOnly.FromDateTime(DateTime.UtcNow).DayNumber;

    public AppSettings Settings { get; set; } = settings;

    /// <summary>
    /// Checks whether a location can still be entered.
    /// </summary>
    public bool Exists(Location location) => location.IsHome || (location.Path is { } path
        ? Directory.Exists(path) : Find(location.CategoryId)?.Kind == ItemKind.Category);

    /// <summary>
    /// Gets a tracked entry, resolving link target information.
    /// </summary>
    public WorkspaceItem? Find(string? id)
    {
        if (id is null)
        {
            return null;
        }

        using var metadata = store.Open();
        return metadata.Find(id) is { } item ? ToWorkspaceItem(item) : null;
    }

    /// <summary>
    /// Gets the display name for a pane location.
    /// </summary>
    public string Name(Location location) => location.IsHome ? "Home" : location.Path is { } path
        ? NativePaths.Name(path) : Find(location.CategoryId)?.Name ?? "Missing category";

    /// <summary>
    /// Gets the actual parent, rather than where the user came from.
    /// </summary>
    public Location? Parent(Location location)
    {
        if (location.IsHome)
        {
            return null;
        }

        if (location.Path is { } path)
        {
            return Directory.GetParent(path) is { } parent ? new Location(parent.FullName) : null;
        }

        using var metadata = store.Open();
        return CategoryParent(metadata, location.CategoryId!);
    }

    /// <summary>
    /// Loads native and virtual items and checks the tracked entries shown in this location.
    /// </summary>
    public IReadOnlyList<WorkspaceItem> GetItems(Location location,
        CancellationToken cancellation = default)
    {
        if (location.Path is { } folder)
        {
            RecoverBySidecar(folder);
        }

        using var metadata = store.Open();
        var stored = metadata.Children(location.Address).Select(ToWorkspaceItem).ToList();
        var branchToTargets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var promotionUsage = new Lazy<Dictionary<string, List<(string Path, double Usage)>>>(
            () => ReadPromotionUsage(metadata, location.Path, cancellation));
        var result = stored.Where(item => (item.Path is null || item.IsLink) &&
            IsPromotionVisible(location.Path, item, promotionUsage, branchToTargets) &&
            (!location.IsHome || !NativePaths.IsRoot(item.Path))).ToList();
        if (location.Path is { } path)
        {
            var native = stored.Where(item => !item.IsLink && item.Path is not null)
                .ToDictionary(item => item.Path!, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos())
            {
                cancellation.ThrowIfCancellationRequested();
                if (entry.Name.Equals(NativePaths.SidecarDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                ItemKind kind = entry is DirectoryInfo ? ItemKind.Folder : ItemKind.File;
                var item = native.Remove(entry.FullName, out var match) && match.Kind == kind
                    ? match : new WorkspaceItem(null, entry.Name, kind, entry.FullName);
                result.Add(item with
                {
                    Name = entry.Name,
                    Modified = entry.LastWriteTimeUtc,
                    Missing = false,
                    IsHidden = entry.Attributes.HasFlag(FileAttributes.Hidden)
                });
                if (item.Missing)
                {
                    metadata.SetMissing(item.Id!, null);
                }
            }

            foreach (var absent in native.Values)
            {
                metadata.SetMissing(absent.Id!, Now());
            }
        }

        var itemIdToUsageScore = CalculateUsageScores(metadata, result);
        for (int index = 0; index < result.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var item = result[index];
            if (item.IsLink && item.Path is { } targetPath)
            {
                bool missing = IsMissing(item, targetPath);
                if (missing != item.Missing)
                {
                    metadata.SetMissing(item.TargetId!, missing ? Now() : null);
                    item = item with { Missing = missing };
                }
            }

            string? targetLocationPath = item.Kind == ItemKind.CategoryLink && item.TargetId is { } targetId
                ? ResolveCategoryPath(metadata, targetId)
                : null;

            result[index] = item with
            {
                Usage = NativePaths.IsRoot(item.Path) ? 0 : UsageScoring.GetItemScore(
                    UsageIdentity(item), itemIdToUsageScore, location.IsHome && item.Automatic),
                IsHidden = HasHiddenAttribute(item),
                TargetLocationPath = targetLocationPath
            };
        }

        return result;
    }

    /// <summary>
    /// Lists semantic relationships for an item, independently of its membership in categories.
    /// </summary>
    public IReadOnlyList<WorkspaceItem> Related(WorkspaceItem? item)
    {
        using var metadata = store.Open();
        var id = IdOf(metadata, item);
        return id is null ? [] : metadata.Related(id).Select(ToWorkspaceItem)
            .Select(item => item with { IsHidden = HasHiddenAttribute(item) }).ToList();
    }

    private static bool HasHiddenAttribute(WorkspaceItem item)
    {
        // Windows marks drive roots with Hidden and System attributes even though drives are not hidden folders.
        if (item.Path is not { } path || Path.GetDirectoryName(path) is null)
        {
            return false;
        }

        try
        {
            return File.GetAttributes(path).HasFlag(FileAttributes.Hidden);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Returns both the native category parent and categories containing a link to the location.
    /// </summary>
    public IReadOnlyList<WorkspaceItem> ContainingCategories(Location location)
    {
        using var metadata = store.Open();
        var id = IdOf(metadata, LocationItem(location));
        return id is null ? [] : metadata.ContainingCategories(id, (int)ItemKind.Category)
            .Select(ToWorkspaceItem).ToList();
    }

    /// <summary>
    /// Represents a location as an item, or returns null for the built-in Home page.
    /// </summary>
    public WorkspaceItem? LocationItem(Location location) => location.IsHome ? null : location.Path is { } path
        ? new(null, NativePaths.Name(path), ItemKind.Folder, path)
        : Find(location.CategoryId) ?? throw new IOException("This category no longer exists.");

    private static WorkspaceItem ToWorkspaceItem(StoredItem stored)
    {
        var item = stored.Item;
        var target = stored.Target;
        return new WorkspaceItem(item.Id, item.Name, (ItemKind)item.Kind, target?.Path ?? item.Path,
            item.Target, target?.Name, item.Pin, item.Automatic, (target?.Missing ?? item.Missing) is not null,
            item.Modified is { } time ? DateTimeOffset.FromUnixTimeSeconds(time).UtcDateTime : null)
        {
            IsStoredOnHome = item.Parent == Location.Home.Address
        };
    }

    private static string? IdOf(MetadataSession metadata, WorkspaceItem? item) =>
        item is { Id: null, TargetId: null, Path: { } path } ? metadata.FindPath(path)?.Id : item?.Id;

    private static Location? CategoryParent(MetadataSession metadata, string id) =>
        metadata.Find(id)?.Item.Parent is { } parent ? Location.Parse(parent) : null;

    private static string? ResolveCategoryPath(MetadataSession metadata, string targetCategoryId)
    {
        var target = metadata.Find(targetCategoryId)?.Item;
        if (target is null || string.IsNullOrWhiteSpace(target.Parent))
        {
            return null;
        }

        var categoryNames = new Stack<string>();
        categoryNames.Push(target.Name);
        string? parentAddress = target.Parent;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            WorkspaceAddress.CategoryPrefix + target.Id
        };
        while (!string.IsNullOrWhiteSpace(parentAddress) &&
               parentAddress.StartsWith(WorkspaceAddress.CategoryPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (!seen.Add(parentAddress))
            {
                return null;
            }

            string categoryId = parentAddress[WorkspaceAddress.CategoryPrefix.Length..];
            var category = metadata.Find(categoryId)?.Item;
            if (category is null)
            {
                return null;
            }

            categoryNames.Push(category.Name);
            parentAddress = category.Parent;
        }

        if (string.IsNullOrWhiteSpace(parentAddress))
        {
            return null;
        }

        if (parentAddress.Equals(Location.Home.Address, StringComparison.OrdinalIgnoreCase))
        {
            return "Home\\" + string.Join('\\', categoryNames);
        }

        return NativePaths.Prefix(parentAddress) + string.Join('\\', categoryNames);
    }

    private static string NewId() => Guid.NewGuid().ToString("N");
    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
}
