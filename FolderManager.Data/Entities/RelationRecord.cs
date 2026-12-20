namespace FolderManager.Data.Entities;

/// <summary>
/// A persisted two-way relationship, stored with ordered endpoints.
/// </summary>
internal sealed class RelationRecord
{
    /// <summary>
    /// The workspace item ID that sorts first by ordinal comparison.
    /// </summary>
    public required string A { get; init; }

    /// <summary>
    /// The other workspace item ID, which must sort strictly after <see cref="A"/> by ordinal comparison.
    /// </summary>
    public required string B { get; init; }
}
