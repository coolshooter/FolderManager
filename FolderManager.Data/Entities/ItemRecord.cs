namespace FolderManager.Data.Entities;

/// <summary>
/// A persisted native item, category, or shortcut.
/// </summary>
internal sealed class ItemRecord
{
    /// <summary>
    /// The workspace item ID, which remains stable across renames and moves.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The stored item type: 0 = folder, 1 = file, 2 = category,
    /// 3 = folder link, 4 = file link, and 5 = category link.
    /// </summary>
    public int Kind { get; init; }

    /// <summary>
    /// The filesystem name of a native item, or the display label of a category or link.
    /// A link label can differ from its target's name.
    /// </summary>
    public required string Name { get; set; }

    /// <summary>
    /// The last known full filesystem path of a tracked file or folder; null for categories and links.
    /// </summary>
    public string? Path { get; set; }

    /// <summary>
    /// The containing folder path, <c>category:&lt;id&gt;</c>, or <c>home:</c> address.
    /// Null when no parent is recorded, as for a filesystem root.
    /// </summary>
    public string? Parent { get; set; }

    /// <summary>
    /// The workspace item ID of the link's destination; null for non-links.
    /// </summary>
    public string? Target { get; init; }

    /// <summary>
    /// The pin level: 0 = unpinned, 1 = pinned, and 2 = double-pinned.
    /// </summary>
    public int Pin { get; set; }

    /// <summary>
    /// Whether the link was generated from usage activity.
    /// </summary>
    public bool Automatic { get; init; }

    /// <summary>
    /// The recorded metadata change time in Unix seconds, or null if unset.
    /// This timestamp is independent of the filesystem's last-write time.
    /// </summary>
    public long? Modified { get; set; }

    /// <summary>
    /// When the native item was first marked missing in the current absence, in Unix seconds.
    /// Null when the record is not marked missing.
    /// </summary>
    public long? Missing { get; set; }

    /// <summary>
    /// A recovery signature derived from the names and types of a folder's immediate entries,
    /// or null if none was recorded. It does not include file contents.
    /// </summary>
    public string? Fingerprint { get; set; }
}
