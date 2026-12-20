namespace FolderManager.Domain;

/// <summary>
/// The total interaction weight for one item on one UTC day.
/// </summary>
public sealed record DailyUsage(string ItemId, string? Path, string? Parent, int Day, double Weight)
{
    /// <summary>
    /// Gets the native destination path when the activity belongs to a shortcut.
    /// </summary>
    public string? TargetPath { get; init; }
}
