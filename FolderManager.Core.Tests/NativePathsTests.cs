using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.Core.Tests;

/// <summary>
/// Verifies native path rules using synthetic addresses.
/// </summary>
[TestClass]
public sealed class NativePathsTests
{
    /// <summary>
    /// Absolute filesystem roots are excluded, while paths below them remain eligible.
    /// </summary>
    [TestMethod]
    public void IsRootDistinguishesRootsFromDescendants()
    {
        string root = OperatingSystem.IsWindows() ? @"Z:\" : "/";

        Assert.IsTrue(NativePaths.IsRoot(root));
        Assert.IsFalse(NativePaths.IsRoot(Path.Combine(root, "Reports")));
        Assert.IsFalse(NativePaths.IsRoot("Reports"));
        Assert.IsFalse(NativePaths.IsRoot(null));
    }

    /// <summary>
    /// Walks upward from a missing item path to return the deepest existing ancestor folder.
    /// </summary>
    [TestMethod]
    public void FindDeepestExistingFolderReturnsDeepestExistingAncestor()
    {
        // Arrange
        string root = OperatingSystem.IsWindows() ? @"Z:\" : "/";
        string projects = Path.Combine(root, "Projects");
        string missingSubfolder = Path.Combine(projects, "Alpha", "Beta");
        string missingFile = Path.Combine(missingSubfolder, "notes.txt");
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root, projects };

        // Act
        string? resolved = NativePaths.FindDeepestExistingFolder(missingFile, existing.Contains);

        // Assert
        Assert.AreEqual(projects, resolved);
    }

    /// <summary>
    /// Returns the filesystem root when no nearer ancestor folder exists.
    /// </summary>
    [TestMethod]
    public void FindDeepestExistingFolderFallsBackToRoot()
    {
        // Arrange
        string root = OperatingSystem.IsWindows() ? @"Z:\" : "/";
        string missingFolder = Path.Combine(root, "Moved", "Sub");
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root };

        // Act
        string? resolved = NativePaths.FindDeepestExistingFolder(missingFolder, existing.Contains);

        // Assert
        Assert.AreEqual(root, resolved);
    }

    /// <summary>
    /// Returns null when the path is empty, relative, or has no existing ancestor folder.
    /// </summary>
    [TestMethod]
    public void FindDeepestExistingFolderReturnsNullWhenUnavailable()
    {
        // Arrange
        string root = OperatingSystem.IsWindows() ? @"Z:\" : "/";
        string missingPath = Path.Combine(root, "Gone", "file.txt");

        // Act & Assert
        Assert.IsNull(NativePaths.FindDeepestExistingFolder(missingPath, _ => false));
        Assert.IsNull(NativePaths.FindDeepestExistingFolder(null, _ => true));
        Assert.IsNull(NativePaths.FindDeepestExistingFolder("", _ => true));
        Assert.IsNull(NativePaths.FindDeepestExistingFolder("relative\\file.txt", _ => true));
        Assert.IsNull(NativePaths.FindDeepestExistingFolder(root, _ => true));
    }

    /// <summary>
    /// Computes relative paths from a physical folder to folder, file, and category link targets.
    /// </summary>
    [TestMethod]
    [DataRow(@"C:\Projects", ItemKind.FolderLink, @"C:\Projects\Alpha\Beta", null, @"Alpha\Beta")]
    [DataRow(@"C:\Projects", ItemKind.FileLink, @"C:\Projects\Alpha\Beta\notes.txt", null, @"Alpha\Beta\notes.txt")]
    [DataRow(@"C:\Projects\Alpha", ItemKind.FileLink, @"C:\Projects\Gamma\notes.txt", null, @"..\Gamma\notes.txt")]
    [DataRow(@"C:\Projects\Alpha", ItemKind.FolderLink, @"C:\Projects\Beta", null, @"..\Beta")]
    [DataRow(@"C:\Projects", ItemKind.CategoryLink, null, @"C:\Projects\Work\Q1", @"Work\Q1")]
    [DataRow(@"C:\Projects", ItemKind.CategoryLink, null, @"C:\Projects\Reports", "Reports")]
    [DataRow(@"C:\Projects", ItemKind.FileLink, @"D:\Archive\2026\report.txt", null, @"D:\Archive\2026\report.txt")]
    [DataRow(@"C:\Projects", ItemKind.CategoryLink, null, @"Home\Work\Reports", @"Home\Work\Reports")]
    public void GetRelativeLinkPathResolvesSupportedLinkTypesOutsideCategories(
        string currentPath, ItemKind kind, string? targetPath, string? targetLocationPath, string expected)
    {
        // Arrange
        var location = new Location(currentPath);
        var item = new WorkspaceItem("link-1", "Entry", kind, targetPath, TargetId: "target-1", TargetName: "Entry")
        {
            TargetLocationPath = targetLocationPath
        };

        // Act
        string? relative = NativePaths.GetRelativeLinkPath(location, item);

        // Assert
        Assert.AreEqual(expected, relative);
    }

    /// <summary>
    /// Computes relative paths from built-in Home for Home-rooted categories and physical targets.
    /// </summary>
    [TestMethod]
    [DataRow(ItemKind.CategoryLink, null, @"Home\Work\Q1", @"Work\Q1")]
    [DataRow(ItemKind.CategoryLink, null, @"Home\Reports", "Reports")]
    [DataRow(ItemKind.FileLink, @"C:\Projects\notes.txt", null, @"C:\Projects\notes.txt")]
    public void GetRelativeLinkPathResolvesFromHome(
        ItemKind kind, string? targetPath, string? targetLocationPath, string expected)
    {
        // Arrange
        var item = new WorkspaceItem("link-1", "Entry", kind, targetPath, TargetId: "target-1", TargetName: "Entry")
        {
            TargetLocationPath = targetLocationPath
        };

        // Act
        string? relative = NativePaths.GetRelativeLinkPath(Location.Home, item);

        // Assert
        Assert.AreEqual(expected, relative);
    }

    /// <summary>
    /// Suppresses relative paths inside categories, for custom-named links, and for non-link items.
    /// </summary>
    [TestMethod]
    public void GetRelativeLinkPathReturnsNullInsideCategoriesForCustomNamesAndForNonLinks()
    {
        // Arrange
        var categoryLocation = new Location(null, "cat-1");
        var folderLocation = new Location(@"C:\Projects");
        var folderLink = new WorkspaceItem("l1", "Beta", ItemKind.FolderLink, @"C:\Projects\Alpha\Beta", "t1", "Beta");
        var fileLink = new WorkspaceItem("l2", "notes.txt", ItemKind.FileLink, @"C:\Projects\Alpha\notes.txt", "t2", "notes.txt");
        var customFileLink = new WorkspaceItem("l4", "My Notes", ItemKind.FileLink, @"C:\Projects\Alpha\notes.txt", "t2", "notes.txt");
        var categoryLink = new WorkspaceItem("l3", "Work", ItemKind.CategoryLink, null, "t3", "Work")
        {
            TargetLocationPath = @"C:\Projects\Alpha\Work"
        };
        var nativeFile = new WorkspaceItem(null, "notes.txt", ItemKind.File, @"C:\Projects\notes.txt");

        // Act & Assert
        Assert.IsNull(NativePaths.GetRelativeLinkPath(categoryLocation, folderLink));
        Assert.IsNull(NativePaths.GetRelativeLinkPath(categoryLocation, fileLink));
        Assert.IsNull(NativePaths.GetRelativeLinkPath(categoryLocation, categoryLink));
        Assert.IsNull(NativePaths.GetRelativeLinkPath(folderLocation, customFileLink));
        Assert.IsNull(NativePaths.GetRelativeLinkPath(folderLocation, nativeFile));
    }

    /// <summary>
    /// Rejects null or whitespace path arguments explicitly.
    /// </summary>
    [TestMethod]
    public void GetRelativePathValidatesArguments()
    {
        // Act & Assert
        Assert.ThrowsExactly<ArgumentNullException>(() => NativePaths.GetRelativeLinkPath(null!,
            new WorkspaceItem(null, "a", ItemKind.File, @"C:\a")));
        Assert.ThrowsExactly<ArgumentNullException>(() => NativePaths.GetRelativeLinkPath(Location.Home, null!));
        Assert.ThrowsExactly<ArgumentException>(() => NativePaths.GetRelativePath(" ", @"C:\Projects"));
        Assert.ThrowsExactly<ArgumentException>(() => NativePaths.GetRelativePath(@"C:\Projects", ""));
    }
}
