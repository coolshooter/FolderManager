namespace FolderManager.Core;

/// <summary>
/// Represents a missing workspace item arranged under its nearest missing folder ancestor.
/// </summary>
public sealed class MissingItemNode
{
    /// <summary>
    /// Initializes a tree node for a missing item and its nested missing descendants.
    /// </summary>
    /// <param name="item">The missing workspace item represented by this node.</param>
    /// <param name="displayLabel">The full path for a top-level item or relative path under its parent node.</param>
    /// <param name="children">Direct child nodes nested under this missing folder.</param>
    public MissingItemNode(WorkspaceItem item, string displayLabel, IReadOnlyList<MissingItemNode> children)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(displayLabel);
        ArgumentNullException.ThrowIfNull(children);

        Item = item;
        DisplayLabel = displayLabel;
        Children = children;
        DescendantCount = children.Sum(child => 1 + child.DescendantCount);
    }

    /// <summary>
    /// Gets the missing workspace item represented by this node.
    /// </summary>
    public WorkspaceItem Item { get; }

    /// <summary>
    /// Gets the label shown in the missing items tree.
    /// </summary>
    public string DisplayLabel { get; }

    /// <summary>
    /// Gets the missing items nested beneath this node.
    /// </summary>
    public IReadOnlyList<MissingItemNode> Children { get; }

    /// <summary>
    /// Gets the total number of missing descendants beneath this node.
    /// </summary>
    public int DescendantCount { get; }

    /// <summary>
    /// Gets a summary suffix describing nested missing items, or an empty string for leaf nodes.
    /// </summary>
    public string NestedSummary => DescendantCount switch
    {
        0 => "",
        1 => " (+1 nested)",
        _ => $" (+{DescendantCount} nested)"
    };

    /// <summary>
    /// Builds a hierarchy of missing items so nested records appear under their nearest missing folder ancestor.
    /// </summary>
    /// <param name="missingItems">The flat list of missing workspace items.</param>
    /// <returns>Top-level missing item nodes ordered with folders before files, then by path.</returns>
    public static IReadOnlyList<MissingItemNode> BuildTree(IEnumerable<WorkspaceItem> missingItems)
    {
        ArgumentNullException.ThrowIfNull(missingItems);

        var items = missingItems
            .OrderBy(item => item.Path?.Length ?? int.MaxValue)
            .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var folderPathToItem = new Dictionary<string, WorkspaceItem>(StringComparer.OrdinalIgnoreCase);
        var parentKeyToChildren = new Dictionary<string, List<WorkspaceItem>>(StringComparer.OrdinalIgnoreCase);
        var roots = new List<WorkspaceItem>();

        foreach (var item in items)
        {
            WorkspaceItem? parent = FindNearestMissingFolder(item.Path, folderPathToItem);
            if (parent is not null)
            {
                if (!parentKeyToChildren.TryGetValue(parent.Key, out var children))
                {
                    children = [];
                    parentKeyToChildren.Add(parent.Key, children);
                }

                children.Add(item);
            }
            else
            {
                roots.Add(item);
            }

            if (!item.IsFile && !string.IsNullOrWhiteSpace(item.Path))
            {
                folderPathToItem.TryAdd(NormalizePath(item.Path), item);
            }
        }

        return OrderByFoldersFirst(roots)
            .Select(root => CreateNode(root, parentPath: null, parentKeyToChildren))
            .ToArray();
    }

    /// <summary>
    /// Counts only top-level missing items, excluding records already nested under a missing ancestor folder.
    /// </summary>
    /// <param name="missingItems">The flat list of missing workspace items.</param>
    /// <returns>The number of top-level missing items.</returns>
    public static int CountTopLevel(IEnumerable<WorkspaceItem> missingItems)
    {
        ArgumentNullException.ThrowIfNull(missingItems);
        return BuildTree(missingItems).Count;
    }

    private static MissingItemNode CreateNode(WorkspaceItem item, string? parentPath,
        IReadOnlyDictionary<string, List<WorkspaceItem>> parentKeyToChildren)
    {
        IReadOnlyList<MissingItemNode> children = parentKeyToChildren.TryGetValue(item.Key, out var nested)
            ? OrderByFoldersFirst(nested)
                .Select(child => CreateNode(child, item.Path, parentKeyToChildren))
                .ToArray()
            : [];

        string label = GetDisplayLabel(item, parentPath);
        return new MissingItemNode(item, label, children);
    }

    private static IOrderedEnumerable<WorkspaceItem> OrderByFoldersFirst(IEnumerable<WorkspaceItem> items) =>
        items
            .OrderBy(item => item.IsFile)
            .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase);

    private static string GetDisplayLabel(WorkspaceItem item, string? parentPath)
    {
        if (string.IsNullOrWhiteSpace(item.Path))
        {
            return item.Name;
        }

        if (!string.IsNullOrWhiteSpace(parentPath))
        {
            string prefix = NativePaths.Prefix(parentPath);
            if (item.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                string relative = item.Path[prefix.Length..];
                if (relative.Length > 0)
                {
                    return relative;
                }
            }
        }

        return item.Path;
    }

    private static WorkspaceItem? FindNearestMissingFolder(string? path,
        IReadOnlyDictionary<string, WorkspaceItem> folderPathToItem)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        string normalized = NormalizePath(path);
        string? current = Path.GetDirectoryName(normalized);
        while (!string.IsNullOrEmpty(current))
        {
            if (folderPathToItem.TryGetValue(NormalizePath(current), out var ancestor))
            {
                return ancestor;
            }

            string? parent = Path.GetDirectoryName(current);
            if (string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            current = parent;
        }

        return null;
    }

    private static string NormalizePath(string path) => Path.TrimEndingDirectorySeparator(path);
}
