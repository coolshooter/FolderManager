namespace FolderManager.Domain;

/// <summary>
/// The identities used to calculate the displayed usage of an item or shortcut.
/// </summary>
public sealed record UsageCandidate(string Key, string? Path, string? TargetId);
