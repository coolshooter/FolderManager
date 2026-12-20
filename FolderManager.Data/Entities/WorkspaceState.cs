namespace FolderManager.Data.Entities;

/// <summary>
/// A workspace-wide marker shared by application instances.
/// </summary>
internal sealed class WorkspaceState
{
    /// <summary>
    /// The marker name. <c>last_scan</c> identifies the daily maintenance claim shared by app instances.
    /// </summary>
    public required string Key { get; init; }

    /// <summary>
    /// The marker's latest value, with units determined by <see cref="Key"/>.
    /// For <c>last_scan</c>, this is the UTC <see cref="System.DateOnly.DayNumber"/> most recently
    /// claimed for maintenance.
    /// </summary>
    public long Value { get; set; }
}
