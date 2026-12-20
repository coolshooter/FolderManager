using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.Core.Tests;

/// <summary>
/// Verifies hierarchy grouping and top-level counting for missing workspace items.
/// </summary>
[TestClass]
public sealed class MissingItemNodeTests
{
    /// <summary>
    /// Nested missing folders and files attach under their nearest missing ancestor folder and show relative labels.
    /// </summary>
    [TestMethod]
    public void BuildTreeGroupsNestedItemsUnderNearestMissingFolder()
    {
        // Arrange
        string root = OperatingSystem.IsWindows() ? @"Z:\" : "/";
        string parentPath = Path.Combine(root, "Projects", "Alpha");
        string childFolderPath = Path.Combine(parentPath, "Docs");
        string nestedFilePath = Path.Combine(childFolderPath, "spec.txt");
        string skippedGapFilePath = Path.Combine(parentPath, "Untracked", "notes.txt");
        string separateFilePath = Path.Combine(root, "Other", "readme.txt");

        WorkspaceItem[] items =
        [
            new("file-deep", "spec.txt", ItemKind.File, nestedFilePath, Missing: true),
            new("file-gap", "notes.txt", ItemKind.File, skippedGapFilePath, Missing: true),
            new("folder-root", "Alpha", ItemKind.Folder, parentPath, Missing: true),
            new("folder-child", "Docs", ItemKind.Folder, childFolderPath, Missing: true),
            new("file-other", "readme.txt", ItemKind.File, separateFilePath, Missing: true)
        ];

        // Act
        var tree = MissingItemNode.BuildTree(items);

        // Assert
        Assert.HasCount(2, tree);
        var alphaNode = tree[0];
        Assert.AreEqual(parentPath, alphaNode.DisplayLabel);
        Assert.AreEqual(3, alphaNode.DescendantCount);
        Assert.AreEqual(" (+3 nested)", alphaNode.NestedSummary);
        Assert.HasCount(2, alphaNode.Children);

        var docsNode = alphaNode.Children[0];
        Assert.AreEqual("Docs", docsNode.DisplayLabel);
        Assert.AreEqual(1, docsNode.DescendantCount);
        Assert.AreEqual(" (+1 nested)", docsNode.NestedSummary);
        Assert.HasCount(1, docsNode.Children);
        Assert.AreEqual("spec.txt", docsNode.Children[0].DisplayLabel);

        var gapNode = alphaNode.Children[1];
        Assert.AreEqual(Path.Combine("Untracked", "notes.txt"), gapNode.DisplayLabel);
        Assert.AreEqual(0, gapNode.DescendantCount);

        Assert.AreEqual(separateFilePath, tree[1].DisplayLabel);
        Assert.AreEqual(0, tree[1].DescendantCount);
    }

    /// <summary>
    /// Orders folders ahead of files at both the root level and within nested children, even when file names sort first.
    /// </summary>
    [TestMethod]
    public void BuildTreeOrdersFoldersBeforeFilesAtEveryLevel()
    {
        // Arrange
        string root = OperatingSystem.IsWindows() ? @"Z:\" : "/";
        string rootFile = Path.Combine(root, "a-root.txt");
        string rootFolder = Path.Combine(root, "z-folder");
        string childFile = Path.Combine(rootFolder, "a-child.txt");
        string childFolder = Path.Combine(rootFolder, "z-sub");

        WorkspaceItem[] items =
        [
            new("root-file", "a-root.txt", ItemKind.File, rootFile, Missing: true),
            new("root-folder", "z-folder", ItemKind.Folder, rootFolder, Missing: true),
            new("child-file", "a-child.txt", ItemKind.File, childFile, Missing: true),
            new("child-folder", "z-sub", ItemKind.Folder, childFolder, Missing: true)
        ];

        // Act
        var tree = MissingItemNode.BuildTree(items);

        // Assert
        Assert.HasCount(2, tree);
        Assert.AreEqual(rootFolder, tree[0].DisplayLabel);
        Assert.AreEqual(rootFile, tree[1].DisplayLabel);

        Assert.HasCount(2, tree[0].Children);
        Assert.AreEqual("z-sub", tree[0].Children[0].DisplayLabel);
        Assert.AreEqual("a-child.txt", tree[0].Children[1].DisplayLabel);
    }

    /// <summary>
    /// Sibling folders with a shared name prefix remain independent top-level nodes.
    /// </summary>
    [TestMethod]
    public void BuildTreeDoesNotNestSiblingWithSharedPrefix()
    {
        // Arrange
        string root = OperatingSystem.IsWindows() ? @"Z:\" : "/";
        string first = Path.Combine(root, "Work");
        string sibling = Path.Combine(root, "Workspace");
        WorkspaceItem[] items =
        [
            new("1", "Work", ItemKind.Folder, first, Missing: true),
            new("2", "Workspace", ItemKind.Folder, sibling, Missing: true)
        ];

        // Act
        var tree = MissingItemNode.BuildTree(items);

        // Assert
        Assert.HasCount(2, tree);
        Assert.AreEqual(2, MissingItemNode.CountTopLevel(items));
    }

    /// <summary>
    /// Top-level count includes only parent missing items and ignores descendants beneath them.
    /// </summary>
    [TestMethod]
    public void CountTopLevelExcludesNestedMissingDescendants()
    {
        // Arrange
        string root = OperatingSystem.IsWindows() ? @"Z:\" : "/";
        string parent = Path.Combine(root, "Archive");
        WorkspaceItem[] items =
        [
            new("1", "Archive", ItemKind.Folder, parent, Missing: true),
            new("2", "2025", ItemKind.Folder, Path.Combine(parent, "2025"), Missing: true),
            new("3", "report.txt", ItemKind.File, Path.Combine(parent, "2025", "report.txt"), Missing: true),
            new("4", "solo.txt", ItemKind.File, Path.Combine(root, "solo.txt"), Missing: true)
        ];

        // Act
        int count = MissingItemNode.CountTopLevel(items);

        // Assert
        Assert.AreEqual(2, count);
    }

    /// <summary>
    /// Missing files never act as parent nodes for other missing items.
    /// </summary>
    [TestMethod]
    public void BuildTreeNeverNestsItemsUnderFiles()
    {
        // Arrange
        string root = OperatingSystem.IsWindows() ? @"Z:\" : "/";
        string filePath = Path.Combine(root, "Container");
        string childPath = Path.Combine(filePath, "child.txt");
        WorkspaceItem[] items =
        [
            new("1", "Container", ItemKind.File, filePath, Missing: true),
            new("2", "child.txt", ItemKind.File, childPath, Missing: true)
        ];

        // Act
        var tree = MissingItemNode.BuildTree(items);

        // Assert
        Assert.HasCount(2, tree);
    }
}
