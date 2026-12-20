namespace FolderManager.Domain;

/// <summary>
/// Defines the reserved address values used for virtual workspace locations.
/// </summary>
public static class WorkspaceAddress
{
    /// <summary>
    /// Identifies a category address and precedes its stored item ID.
    /// </summary>
    public const string CategoryPrefix = "category:";

    /// <summary>
    /// Identifies the built-in Home page and serves as the parent address of its entries.
    /// </summary>
    public const string Home = "home:";
}
