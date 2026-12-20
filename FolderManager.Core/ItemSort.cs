namespace FolderManager.Core;

/// <summary>
/// The sort column and direction for an item list. Defaults to highest usage first.
/// </summary>
public readonly record struct ItemSort(SortMode Mode, bool Reversed = false)
{
    public bool Descending => (Mode is SortMode.Usage or SortMode.Modified) != Reversed;

    /// <summary>
    /// Selects a column in its default direction or reverses the current one.
    /// </summary>
    public ItemSort Select(SortMode column) => new(column, Mode == column && !Reversed);
}
