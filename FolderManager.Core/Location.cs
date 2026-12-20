using FolderManager.Domain;

namespace FolderManager.Core;

/// <summary>
/// A filesystem folder, a category addressed by ID, or the built-in Home page.
/// </summary>
public sealed record Location(string? Path, string? CategoryId = null)
{
    public static Location Home { get; } = new(Path: null);

    public bool IsHome => Path is null && CategoryId is null;

    /// <summary>
    /// Returns the address accepted by the workspace's address bar.
    /// </summary>
    public string Address =>
        IsHome ? WorkspaceAddress.Home : Path ?? WorkspaceAddress.CategoryPrefix + CategoryId;

    /// <summary>
    /// Compares addresses using Windows filesystem case rules.
    /// </summary>
    public bool SameAs(Location? other) =>
        other is not null && StringComparer.OrdinalIgnoreCase.Equals(Address, other.Address);

    /// <summary>
    /// Parses a folder, category, or built-in Home address.
    /// </summary>
    public static Location Parse(string address)
    {
        address = Environment.ExpandEnvironmentVariables(address.Trim().Trim('"'));

        if (address.Equals(Home.Address, StringComparison.OrdinalIgnoreCase))
        {
            return Home;
        }

        return address.StartsWith(WorkspaceAddress.CategoryPrefix, StringComparison.OrdinalIgnoreCase)
            ? new Location(null, address[WorkspaceAddress.CategoryPrefix.Length..])
            : new Location(System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(address)));
    }
}
