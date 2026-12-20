using FolderManager.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.IntegrationTests;

/// <summary>
/// Verifies that resetting usage clears scores without removing workspace items.
/// </summary>
[TestClass]
public sealed class UsageResetTests
{
    /// <summary>
    /// Resetting a file or category link clears its own usage and its target's contributing activity.
    /// </summary>
    [TestMethod]
    [DataRow(ItemKind.File)]
    [DataRow(ItemKind.Category)]
    public void ResetLinkClearsUsageWithoutRemovingLinkOrTarget(ItemKind kind)
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var target = workspace.Create(test.Root, "Target", kind);
        var shortcuts = workspace.Create(Location.Home, "Shortcuts", ItemKind.Category).Destination();
        var link = workspace.CreateLink(shortcuts, target);
        workspace.RecordUse(link);
        if (kind == ItemKind.Category)
        {
            var child = workspace.Create(target.Destination(), "Child", ItemKind.Category);
            workspace.RecordUse(child);
        }

        // Act
        workspace.ResetUsage(link);

        // Assert
        Assert.AreEqual(0d, workspace.GetItems(shortcuts).Single().Usage);
        Assert.AreEqual(0d, workspace.GetItems(test.Root).Single(item => item.Name == target.Name).Usage);
        Assert.IsNotNull(workspace.Find(link.Id));
    }

    /// <summary>
    /// A folder that has never been tracked can still have usage from tracked descendants.
    /// </summary>
    [TestMethod]
    public void ResetUntrackedFolderClearsDescendantUsageOnlyInsideFolder()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var folder = new Location(Directory.CreateDirectory(Path.Combine(test.Root.Path!, "Logs")).FullName);
        var child = workspace.Create(folder, "latest.log", ItemKind.File);
        var neighbor = workspace.Create(test.Root, "neighbor.log", ItemKind.File);
        workspace.RecordUse(child);
        workspace.RecordUse(neighbor);
        var row = workspace.GetItems(test.Root).Single(item => item.Path == folder.Path);
        Assert.IsNull(row.Id);
        Assert.AreEqual(1d, row.Usage);

        // Act
        workspace.ResetUsage(row);

        // Assert
        Assert.AreEqual(0d, workspace.GetItems(folder).Single().Usage);
        Assert.AreEqual(1d, workspace.GetItems(test.Root).Single(item => item.Path == neighbor.Path).Usage);
    }
}
