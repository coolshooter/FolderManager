using FolderManager.Data;
using FolderManager.Domain;

namespace FolderManager.Core;

public sealed partial class Workspace
{
    /// <summary>
    /// Applies the current promotion rules once to Usage recorded by an older app version.
    /// </summary>
    public void UpgradePromotedLinks()
    {
        if (Settings.OtherAutomaticLinkLimit == 0)
        {
            return;
        }

        using var metadata = store.Open(write: true);
        if (metadata.AdvanceState("link_promotion_version", 1))
        {
            RefreshPromotedLinks(metadata);
            metadata.Commit();
        }
    }

    /// <summary>
    /// Creates newly eligible native shortcuts after the promotion preferences change.
    /// </summary>
    public void RefreshPromotedLinks()
    {
        if (Settings.OtherAutomaticLinkLimit == 0)
        {
            return;
        }

        using var metadata = store.Open(write: true);
        RefreshPromotedLinks(metadata);
        metadata.Commit();
    }

    private void RefreshPromotedLinks(MetadataSession metadata)
    {
        var parentToChildren = ReadPromotionUsage(metadata);
        foreach (string branch in parentToChildren.Keys)
        {
            if (Path.GetDirectoryName(branch) is { } source)
            {
                AddPromotedLinks(metadata, branch, source, parentToChildren);
            }
        }
    }

    private void PromoteNativeBranch(MetadataSession metadata, string path)
    {
        if (Settings.OtherAutomaticLinkLimit == 0)
        {
            return;
        }

        var branches = new List<(string Branch, string Source)>();
        for (string? branch = Path.GetDirectoryName(path);
             branch is not null && Path.GetDirectoryName(branch) is { } source;
             branch = source)
        {
            branches.Add((branch, source));
        }

        if (branches.Count == 0)
        {
            return;
        }

        var parentToChildren = ReadPromotionUsage(metadata, branches[^1].Branch);
        foreach (var (branch, source) in branches)
        {
            AddPromotedLinks(metadata, branch, source, parentToChildren);
        }
    }

    private void AddPromotedLinks(MetadataSession metadata, string branch, string source,
        IReadOnlyDictionary<string, List<(string Path, double Usage)>> parentToChildren)
    {
        foreach (string target in SelectPromotionTargets(branch, parentToChildren))
        {
            var tracked = metadata.FindPath(target);
            var kind = tracked is not null ? (ItemKind)tracked.Kind : ItemKind.Folder;
            string name = NativePaths.Name(target);
            string id = tracked?.Id ?? Track(metadata, new WorkspaceItem(null, name, kind, target));
            AddAutomaticLink(metadata, kind, name, source, id);
        }
    }

    private bool IsPromotionVisible(string? source, WorkspaceItem item,
        Lazy<Dictionary<string, List<(string Path, double Usage)>>> promotionUsage,
        Dictionary<string, HashSet<string>> branchToTargets)
    {
        if (!item.Automatic || item.Pin > 0 || source is null || !Path.IsPathFullyQualified(source) ||
            item.Path is not { } path)
        {
            return true;
        }

        string prefix = NativePaths.Prefix(source);
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string relative = path[prefix.Length..];
        int separator = relative.IndexOf(Path.DirectorySeparatorChar);
        if (separator < 0)
        {
            return false;
        }

        string branch = prefix + relative[..separator];
        if (!branchToTargets.TryGetValue(branch, out var targets))
        {
            targets = SelectPromotionTargets(branch, promotionUsage.Value)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            branchToTargets.Add(branch, targets);
        }

        return targets.Contains(path);
    }

    private IEnumerable<string> SelectPromotionTargets(string branch,
        IReadOnlyDictionary<string, List<(string Path, double Usage)>> parentToChildren)
    {
        var promotion = new LinkPromotion(Settings.FrequentItemUsagePercent, Settings.FrequentItemsPerFolderLimit);
        return promotion.SelectTargets(branch, path => parentToChildren.GetValueOrDefault(path) ?? []);
    }

    private static Dictionary<string, List<(string Path, double Usage)>> ReadPromotionUsage(
        MetadataSession metadata, string? branch = null, CancellationToken cancellation = default)
    {
        int today = Today;
        var pathToUsage = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var parentToChildren = new Dictionary<string, List<(string Path, double Usage)>>(
            StringComparer.OrdinalIgnoreCase);
        var totals = metadata.NativeDescendantUsage(branch is null ? null : NativePaths.Prefix(branch),
            today - UsageScoring.RetentionDays);
        var pathToDirectUsage = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var total in totals)
        {
            cancellation.ThrowIfCancellationRequested();
            string path = total.Path!;
            pathToDirectUsage[path] = pathToDirectUsage.GetValueOrDefault(path) +
                total.Weight * UsageScoring.Decay(today - total.Day);
        }

        foreach (var (usedPath, usage) in pathToDirectUsage)
        {
            cancellation.ThrowIfCancellationRequested();
            if (usage <= 0 || (!File.Exists(usedPath) && !Directory.Exists(usedPath)))
            {
                continue;
            }

            // Aggregate descendants even when their intermediate folders were never opened directly.
            for (string? path = usedPath; path is not null && !NativePaths.IsRoot(path) &&
                 !path.Equals(branch, StringComparison.OrdinalIgnoreCase); path = Path.GetDirectoryName(path))
            {
                pathToUsage[path] = pathToUsage.GetValueOrDefault(path) + usage;
            }
        }

        foreach (var (path, usage) in pathToUsage)
        {
            string parent = Path.GetDirectoryName(path)!;
            if (!parentToChildren.TryGetValue(parent, out var children))
            {
                children = [];
                parentToChildren.Add(parent, children);
            }

            children.Add((path, usage));
        }

        return parentToChildren;
    }
}
