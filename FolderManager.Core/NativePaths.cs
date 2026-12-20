namespace FolderManager.Core;

/// <summary>
/// Filesystem name and ancestry rules shared by workspace operations.
/// </summary>
public static class NativePaths
{
    /// <summary>
    /// The reserved directory holding optional Folder Manager IDs.
    /// </summary>
    public const string SidecarDirectory = ".foldermanager";

    /// <summary>
    /// Checks whether an absolute path names a filesystem root without accessing the disk.
    /// </summary>
    public static bool IsRoot(string? path) => path is not null && Path.IsPathFullyQualified(path) &&
        string.Equals(path, Path.GetPathRoot(path), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Gets the display name for a native item, including filesystem roots.
    /// </summary>
    public static string Name(string path)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return name.Length == 0 ? path : name;
    }

    /// <summary>
    /// Checks equality or descent without confusing sibling paths with a shared prefix.
    /// </summary>
    public static bool Within(string path, string root) => path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(Prefix(root), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Changes a path's base only if it is at or below the old base.
    /// </summary>
    public static string Rebase(string path, string oldBase, string newBase) =>
        path.Equals(oldBase, StringComparison.OrdinalIgnoreCase) ? newBase :
        Within(path, oldBase) ? Path.Combine(newBase, path[Prefix(oldBase).Length..]) : path;

    /// <summary>
    /// Gets a path prefix ending with a directory separator.
    /// </summary>
    public static string Prefix(string path) => Path.EndsInDirectorySeparator(path)
        ? path : path + Path.DirectorySeparatorChar;

    /// <summary>
    /// Finds the deepest existing ancestor directory for a filesystem path.
    /// </summary>
    /// <param name="path">The absolute path of the missing file or folder.</param>
    /// <returns>The deepest existing ancestor directory path, or null when none exists.</returns>
    public static string? FindDeepestExistingFolder(string? path) =>
        FindDeepestExistingFolder(path, Directory.Exists);

    /// <summary>
    /// Finds the deepest existing ancestor directory for a filesystem path using the supplied existence check.
    /// </summary>
    /// <param name="path">The absolute path of the missing file or folder.</param>
    /// <param name="directoryExists">Returns true when a candidate directory path exists.</param>
    /// <returns>The deepest existing ancestor directory path, or null when none exists.</returns>
    public static string? FindDeepestExistingFolder(string? path, Func<string, bool> directoryExists)
    {
        ArgumentNullException.ThrowIfNull(directoryExists);

        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            return null;
        }

        string normalized = Path.TrimEndingDirectorySeparator(path);
        string? current = Path.GetDirectoryName(normalized);
        while (!string.IsNullOrEmpty(current))
        {
            if (directoryExists(current))
            {
                return current;
            }

            string? parent = Path.GetDirectoryName(current);
            if (string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            current = parent;
        }

        return null;
    }

    /// <summary>
    /// Computes the relative path from a non-category location to a link's target.
    /// Returns null when the current location is a category, the item is not a link, the link has a
    /// custom name different from its target, or the target path cannot be determined.
    /// </summary>
    /// <param name="currentLocation">The location currently displayed in the pane.</param>
    /// <param name="item">The workspace item to format.</param>
    public static string? GetRelativeLinkPath(Location currentLocation, WorkspaceItem item)
    {
        ArgumentNullException.ThrowIfNull(currentLocation);
        ArgumentNullException.ThrowIfNull(item);

        if (currentLocation.CategoryId is not null || !item.IsLink ||
            (item.TargetName is { } targetName && targetName != item.Name))
        {
            return null;
        }

        string? targetPath = !string.IsNullOrWhiteSpace(item.TargetLocationPath)
            ? item.TargetLocationPath
            : item.Path;
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return null;
        }

        string? currentLocationPath = currentLocation.IsHome ? "Home" : currentLocation.Path;
        return string.IsNullOrWhiteSpace(currentLocationPath)
            ? null
            : GetRelativePath(currentLocationPath, targetPath);
    }

    /// <summary>
    /// Computes a relative Windows-style path between two display locations (physical folders or
    /// Home-rooted category trails). Returns the full destination path when the two locations do not
    /// share a common root.
    /// </summary>
    /// <param name="fromPath">The starting location path, such as a folder path or <c>Home</c>.</param>
    /// <param name="toPath">The destination location path.</param>
    public static string GetRelativePath(string fromPath, string toPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fromPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(toPath);

        if (!TrySplitLocationPath(fromPath, out string fromRoot, out string[] fromSegments) ||
            !TrySplitLocationPath(toPath, out string toRoot, out string[] toSegments) ||
            !string.Equals(fromRoot, toRoot, StringComparison.OrdinalIgnoreCase))
        {
            return toPath;
        }

        int common = 0;
        int limit = Math.Min(fromSegments.Length, toSegments.Length);
        while (common < limit &&
               string.Equals(fromSegments[common], toSegments[common], StringComparison.OrdinalIgnoreCase))
        {
            common++;
        }

        int upCount = fromSegments.Length - common;
        int downCount = toSegments.Length - common;
        if (upCount == 0 && downCount == 0)
        {
            return ".";
        }

        var parts = new string[upCount + downCount];
        Array.Fill(parts, "..", 0, upCount);
        Array.Copy(toSegments, common, parts, upCount, downCount);
        return string.Join('\\', parts);
    }

    private static bool TrySplitLocationPath(string path, out string root, out string[] segments)
    {
        string normalized = path.Replace('/', '\\').Trim();
        if (normalized.Equals("Home", StringComparison.OrdinalIgnoreCase))
        {
            root = "Home";
            segments = [];
            return true;
        }

        if (normalized.StartsWith("Home\\", StringComparison.OrdinalIgnoreCase))
        {
            root = "Home";
            segments = normalized["Home\\".Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            return true;
        }

        if (Path.IsPathFullyQualified(normalized) && Path.GetPathRoot(normalized) is { Length: > 0 } pathRoot)
        {
            root = pathRoot.TrimEnd('\\');
            segments = normalized[pathRoot.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            return true;
        }

        root = "";
        segments = [];
        return false;
    }

    /// <summary>
    /// Validates a single Windows workspace name.
    /// </summary>
    public static string ValidateName(string name)
    {
        name = name.Trim();
        string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        bool device = stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) &&
             "123456789¹²³".Contains(stem[3]));
        if (name.Length is 0 or > 255 || name.EndsWith('.') || device || name.Any(character =>
            character < 32 || "<>:\"/\\|?*".Contains(character)) ||
            name.Equals(SidecarDirectory, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Enter a valid Windows name without reserved characters or names.");
        }

        return name;
    }
}
