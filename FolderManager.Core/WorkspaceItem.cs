namespace FolderManager.Core;

/// <summary>
/// A native, virtual, or linked entry as seen from a pane.
/// </summary>
public sealed record WorkspaceItem(
    string? Id, string Name, ItemKind Kind, string? Path, string? TargetId = null, string? TargetName = null,
    int Pin = 0, bool Automatic = false, bool Missing = false, DateTime? Modified = null, double Usage = 0)
{
    public bool IsHidden { get; init; }

    /// <summary>
    /// Indicates that this stored entry belongs to built-in Home, even when shown in Quick Access.
    /// </summary>
    public bool IsStoredOnHome { get; init; }

    /// <summary>
    /// The display path of a link target when it cannot be derived from <see cref="Path"/> alone,
    /// such as a category link's full hierarchy path.
    /// </summary>
    public string? TargetLocationPath { get; init; }

    public bool IsLink => TargetId is not null;
    public bool IsFile => Kind is ItemKind.File or ItemKind.FileLink;
    public string Key => Id ?? Path ?? Name;
    public string TypeName => Kind switch
    {
        ItemKind.FolderLink => "Folder link",
        ItemKind.FileLink => "File link",
        ItemKind.CategoryLink => "Category link",
        _ => Kind.ToString()
    };

    /// <summary>
    /// Returns the destination for an item that can be entered.
    /// </summary>
    public Location Destination() => Kind switch
    {
        ItemKind.Folder or ItemKind.FolderLink => new Location(Path),
        ItemKind.Category or ItemKind.CategoryLink => new Location(null, TargetId ?? Id),
        _ => throw new InvalidOperationException("Files do not have a workspace location.")
    };
}
