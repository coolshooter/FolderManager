using FolderManager.Data;
using FolderManager.Data.Entities;
using FolderManager.Domain;

namespace FolderManager.Core;

public sealed partial class Workspace
{
    /// <summary>
    /// Returns the most-used category destinations, folder shortcuts, and automatic file links for Quick Access.
    /// </summary>
    public IReadOnlyList<WorkspaceItem> QuickAccessFavorites()
    {
        var settings = Settings;
        if (settings.QuickAccessCategoryLimit == 0 && settings.QuickAccessFolderLimit == 0 &&
            settings.QuickAccessFileLimit == 0)
        {
            return [];
        }

        using var metadata = store.Open();
        var branchToTargets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var promotionUsage = new Lazy<Dictionary<string, List<(string Path, double Usage)>>>(
            () => ReadPromotionUsage(metadata));
        var candidates = metadata.AvailableItems((int)ItemKind.Category, (int)ItemKind.CategoryLink,
                (int)ItemKind.FolderLink, (int)ItemKind.FileLink)
            .Select(row => (Item: ToWorkspaceItem(row), Source: row.Item.Parent))
            .Where(row => row.Item.Kind != ItemKind.FileLink || row.Item.Automatic)
            .Where(row => settings.CanShowItem(row.Item, row.Item.IsStoredOnHome) &&
                !NativePaths.IsRoot(row.Item.Path))
            .Where(row => IsPromotionVisible(row.Source, row.Item, promotionUsage, branchToTargets))
            .Select(row => row.Item).ToList();
        var itemIdToUsageScore = CalculateUsageScores(metadata, candidates);
        var ranked = candidates.Select(item => item with
            {
                Usage = UsageScoring.GetItemScore(UsageIdentity(item), itemIdToUsageScore,
                    item.Automatic)
            })
            .Where(item => item.Usage > 0)
            .OrderByDescending(item => item.Usage)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Key, StringComparer.Ordinal);

        var categories = ranked.Where(item => item.Kind is ItemKind.Category or ItemKind.CategoryLink)
            .DistinctBy(item => item.TargetId ?? item.Id).Take(settings.QuickAccessCategoryLimit);
        var folders = ranked.Where(item => item.Kind == ItemKind.FolderLink)
            .DistinctBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .Where(item => Directory.Exists(item.Path)).Take(settings.QuickAccessFolderLimit);
        var files = ranked.Where(item => item.Kind == ItemKind.FileLink)
            .DistinctBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .Where(item => File.Exists(item.Path)).Take(settings.QuickAccessFileLimit);
        return [.. categories, .. folders, .. files];
    }

    /// <summary>
    /// Counts an interaction and creates eligible shortcuts for the native target.
    /// </summary>
    public void RecordUse(WorkspaceItem? item, double weight = 1)
    {
        if (item is null || NativePaths.IsRoot(item.Path))
        {
            return;
        }

        var real = item.TargetId is { } target ? Find(target) : item;
        if (real is null || real.Missing || NativePaths.IsRoot(real.Path))
        {
            return;
        }

        if (real.Path is { } candidate && IsMissing(real, candidate))
        {
            return;
        }

        bool nativeFolder = real.Kind == ItemKind.Folder && real.Path is not null;
        string? fingerprint = null;
        if (nativeFolder)
        {
            RecoverBySidecar(real.Path!);
            fingerprint = Fingerprint(real.Path!);
        }

        using var metadata = store.Open(write: true);
        string id = Track(metadata, real);
        int today = Today;
        metadata.AddUsage(id, today, weight);
        if (item.IsLink && item.Id is { } link)
        {
            metadata.AddUsage(link, today, weight);
        }

        if (fingerprint is not null)
        {
            metadata.SetFingerprint(id, fingerprint);
        }

        if (real.Path is { } nativePath)
        {
            AddAutomaticLink(metadata, real.Kind, real.Name, Location.Home.Address, id);
            PromoteNativeBranch(metadata, nativePath);
        }

        metadata.Commit();
        if (Settings.WriteFolderIds && nativeFolder)
        {
            WriteSidecar(real.Path!, id);
        }
    }

    /// <summary>
    /// Follows category branches favored by usage and returns the skipped levels.
    /// </summary>
    public (Location Destination, IReadOnlyList<Location> Skipped) PreferredBranch(Location location)
    {
        var skipped = new List<Location>();
        while (location.CategoryId is not null && skipped.Count < 24)
        {
            var items = GetItems(location).Where(item => !item.Missing).ToList();
            if (items.Count == 0 ||
                items.Any(item => item.Kind is not (ItemKind.Category or ItemKind.CategoryLink)))
            {
                break;
            }

            var favorite = items.MaxBy(item => item.Usage)!;
            var destination = favorite.Destination();
            double categoryUsageTotal = items.Sum(item => item.Usage);
            if (!UsageScoring.CanSkipCategoryLevel(favorite.Usage, categoryUsageTotal,
                    Settings.SkipPercent) ||
                location.SameAs(destination) || skipped.Any(item => item.SameAs(destination)))
            {
                break;
            }

            skipped.Add(location);
            location = destination;
        }

        return (location, skipped);
    }

    /// <summary>
    /// Clears usage for the item and, for a link, its target. Container scores also include
    /// descendants, whose contributing usage is cleared without following links inside the container.
    /// </summary>
    public void ResetUsage(WorkspaceItem item)
    {
        if (NativePaths.IsRoot(item.Path))
        {
            return;
        }

        using var metadata = store.Open(write: true);
        var id = IdOf(metadata, item);
        var stored = id is not null ? metadata.Find(id) : null;
        if (item.IsLink)
        {
            if (stored?.Target is not { } target)
            {
                return;
            }

            ClearItemUsage(metadata, (ItemKind)target.Kind, target.Path, target);
            metadata.ClearUsage([stored.Item.Id]);
        }
        else
        {
            ClearItemUsage(metadata, item.Kind, stored?.Item.Path ?? item.Path, stored?.Item);
        }

        if (item.Path is { } path)
        {
            PromoteNativeBranch(metadata, path);
        }

        metadata.Commit();
    }

    private static void ClearItemUsage(MetadataSession metadata, ItemKind kind, string? path,
        ItemRecord? item)
    {
        // A native folder can have tracked descendants even if the folder itself has never been opened.
        var roots = kind == ItemKind.Folder && path is not null && !NativePaths.IsRoot(path)
            ? metadata.EntriesBelowPath(path, NativePaths.Prefix(path)) : [];
        if (item is not null)
        {
            roots.Add(item);
        }

        var ids = WalkHierarchy(metadata, roots, row => (ItemKind)row.Kind == ItemKind.Category
            ? [new Location(null, row.Id).Address] : []);
        metadata.ClearUsage(ids);
    }

    private static string Track(MetadataSession metadata, WorkspaceItem item)
    {
        if (item.Path is not { } path)
        {
            return IdOf(metadata, item) ?? throw new IOException("This category no longer exists.");
        }

        if (metadata.FindPath(path) is { } tracked)
        {
            metadata.MarkSeen(tracked.Id, item.Name);
            return tracked.Id;
        }

        string id = NewId();
        metadata.Insert(new ItemRecord
        {
            Id = id, Kind = (int)item.Kind, Name = item.Name, Path = path,
            Parent = Path.GetDirectoryName(path), Modified = Now()
        });
        return id;
    }

    private static IReadOnlyDictionary<string, double> CalculateUsageScores(MetadataSession metadata,
        IReadOnlyList<WorkspaceItem> items)
    {
        var candidates = items.Where(item => !NativePaths.IsRoot(item.Path)).Select(UsageIdentity).ToArray();
        if (candidates.Length == 0)
        {
            return new Dictionary<string, double>();
        }

        int today = Today;
        var totals = metadata.CurrentUsage(today - UsageScoring.RetentionDays)
            .Where(total => !NativePaths.IsRoot(total.Path) && !NativePaths.IsRoot(total.TargetPath));
        return UsageScoring.Calculate(totals, metadata.CategoryParents((int)ItemKind.Category), candidates, today);
    }

    private static UsageCandidate UsageIdentity(WorkspaceItem item) => new(item.Key, item.Path, item.TargetId);

    private static void AddAutomaticLink(MetadataSession metadata, ItemKind kind, string name, string parent,
        string target)
    {
        if (!metadata.HasShortcut(parent, target))
        {
            InsertShortcut(metadata, parent, kind, name, target, automatic: true);
        }
    }
}
