using FolderManager.Data.Entities;

namespace FolderManager.Data;

/// <summary>
/// A persisted item with the target fields needed to resolve a shortcut.
/// </summary>
internal sealed class StoredItem
{
    public required ItemRecord Item { get; init; }
    public ItemRecord? Target { get; init; }
}
