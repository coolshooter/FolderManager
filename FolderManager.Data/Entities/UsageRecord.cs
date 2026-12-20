namespace FolderManager.Data.Entities;

/// <summary>
/// The persisted interaction weight for one item and UTC day.
/// </summary>
internal sealed class UsageRecord
{
    /// <summary>
    /// The workspace item ID whose usage is recorded; part of the key with <see cref="Day"/>.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The UTC date as a <see cref="System.DateOnly.DayNumber"/>, with 0001-01-01 as day zero.
    /// </summary>
    public int Day { get; init; }

    /// <summary>
    /// The sum of interaction weights credited to the item on this day, before time decay.
    /// </summary>
    public double Weight { get; set; }
}
