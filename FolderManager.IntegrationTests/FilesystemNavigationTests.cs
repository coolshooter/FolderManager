using FolderManager.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.IntegrationTests;

/// <summary>
/// Verifies how workspace navigation presents Windows filesystem entries.
/// </summary>
[TestClass]
public sealed class FilesystemNavigationTests
{
    /// <summary>
    /// Listing exposes hidden files and folders but keeps the app's sidecar out of the results.
    /// </summary>
    [TestMethod]
    public void ListIncludesHiddenFilesAndFolders()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var file = workspace.Create(test.Root, "notes.txt", ItemKind.File);
        var folder = workspace.Create(test.Root, "Archive", ItemKind.Folder);
        workspace.Create(test.Root, "visible.txt", ItemKind.File);
        Directory.CreateDirectory(Path.Combine(test.Root.Path!, NativePaths.SidecarDirectory));
        File.SetAttributes(file.Path!, File.GetAttributes(file.Path!) | FileAttributes.Hidden);
        File.SetAttributes(folder.Path!, File.GetAttributes(folder.Path!) | FileAttributes.Hidden);
        workspace.SetRelation(folder, file, related: true);

        // Act
        var items = workspace.GetItems(test.Root).ToDictionary(item => item.Name);
        var related = workspace.Related(folder).Single();

        // Assert
        Assert.IsTrue(items[file.Name].IsHidden);
        Assert.IsTrue(items[folder.Name].IsHidden);
        Assert.IsTrue(related.IsHidden);
        Assert.IsFalse(items["visible.txt"].IsHidden);
        Assert.IsFalse(items.ContainsKey(NativePaths.SidecarDirectory));
    }

    /// <summary>
    /// Drive roots are never treated as hidden folders despite Windows setting the Hidden attribute.
    /// </summary>
    [TestMethod]
    public void DriveRootLinkIsNotMarkedHidden()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        string driveRoot = Path.GetPathRoot(test.Root.Path!)!;
        var driveItem = new WorkspaceItem(null, "System Drive", ItemKind.Folder, driveRoot);
        var category = workspace.Create(Location.Home, "Drives", ItemKind.Category).Destination();
        workspace.CreateLink(category, driveItem);

        // Act
        var items = workspace.GetItems(category);

        // Assert
        Assert.IsFalse(items.Single(item => item.Path == driveRoot).IsHidden);
    }
}
