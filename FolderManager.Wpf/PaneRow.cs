using FolderManager.Core;

namespace FolderManager.Wpf;

/// <summary>
/// A virtualized list entry, including lightweight navigation and section rows.
/// </summary>
public sealed record PaneRow(string Name, string Symbol, WorkspaceItem? Item = null, string? Action = null,
    bool Related = false, bool IsSection = false, bool IsHint = false,
    WorkspaceItem? RelationSubject = null, int UsageBars = 0)
{
    public string Alias => Item?.TargetName is { } name && name != Name ? $" ({name})" : "";
    public string? Type => Item?.TypeName;
    public string Date => Item?.Modified?.ToLocalTime().ToString("d MMM yyyy") ?? (Item is null ? "" : "—");
    public string Details => Item?.Missing == true ? $"Missing: {Item.Path}" : Item?.Path ?? Name;
    public bool Pinned => Item?.Pin > 0;
    public bool DoublePinned => Item?.Pin == 2;
    public bool Automatic => Item?.Automatic == true;
    public bool Missing => Item?.Missing == true;
    public bool IsHidden => Item?.IsHidden == true;
    public bool ShowsUsage => UsageBars > 0 && !Related;
    public double UsageFillWidth => UsageBars * 5;
    public string UsageDescription => $"Relative usage: {UsageBars} of 4 bars";

    /// <summary>
    /// Draws a divider in the existing gap after the last row of an item group.
    /// </summary>
    public bool EndsItemGroup { get; private init; }

    /// <summary>
    /// Relative path from the current non-category location to the link's target when displayed as
    /// the main name, or empty when the regular name is shown.
    /// </summary>
    public string RelativePath { get; private init; } = "";

    /// <summary>
    /// Indicates whether the relative path replaces the regular item name in the Name column.
    /// </summary>
    public bool ShowsRelativePath => RelativePath.Length > 0;

    /// <summary>
    /// Primary text shown in the Name column, used for accessibility and automation labels.
    /// </summary>
    public string DisplayName => ShowsRelativePath ? RelativePath : Name;

    /// <summary>
    /// Creates rows for the visible, already sorted item list and marks boundaries between item kinds.
    /// </summary>
    /// <param name="items">Sorted items to convert into rows.</param>
    /// <param name="peakUsage">Highest usage score in the current location.</param>
    /// <param name="currentLocation">Current pane location, used to format relative link paths.</param>
    /// <param name="showRelativeLinkPaths">Whether relative link paths are enabled in preferences.</param>
    internal static IEnumerable<PaneRow> CreateItemRows(IReadOnlyList<WorkspaceItem> items, double peakUsage,
        Location? currentLocation = null, bool showRelativeLinkPaths = false)
    {
        for (int index = 0; index < items.Count; index++)
        {
            var item = items[index];
            var nextKind = index + 1 < items.Count ? items[index + 1].Kind : (ItemKind?)null;
            string relativePath = showRelativeLinkPaths && currentLocation is not null
                ? NativePaths.GetRelativeLinkPath(currentLocation, item) ?? ""
                : "";
            yield return For(item, peakUsage: peakUsage) with
            {
                EndsItemGroup = nextKind is not null && item.Kind != nextKind &&
                    (item.Kind, nextKind) is not (ItemKind.Folder, ItemKind.File),
                RelativePath = relativePath
            };
        }
    }

    /// <summary>
    /// Constructs an item row. Peak usage is the highest score in the current location.
    /// </summary>
    public static PaneRow For(WorkspaceItem item, bool related = false, double peakUsage = 0)
    {
        int bars = peakUsage > 0 && !item.Missing
            ? (int)Math.Ceiling(Math.Clamp(item.Usage / peakUsage, 0, 1) * 4) : 0;
        return new(item.Name, item.Kind.ToString(), item, Related: related, UsageBars: bars);
    }

    /// <summary>
    /// Returns the row caption used by accessibility and automation clients.
    /// </summary>
    public override string ToString() => ShowsRelativePath ? RelativePath : Name + Alias;
}
