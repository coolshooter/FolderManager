using FolderManager.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.IntegrationTests;

/// <summary>
/// Tests category, link, usage, and relocation rules.
/// </summary>
[TestClass]
public sealed class OrganizationTests
{
    /// <summary>
    /// Resolving a route through categories and folder links retains the submitted breadcrumb labels.
    /// </summary>
    [TestMethod]
    public void ResolveChildRoutePreservesCategoryAndFolderLinkSteps()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var category = workspace.Create(Location.Home, "Reading", ItemKind.Category).Destination();
        var target = workspace.Create(test.Root, "Logs", ItemKind.Folder);
        workspace.CreateLink(category, target, "Shared logs");
        var archive = workspace.Create(target.Destination(), "Archive", ItemKind.Folder).Destination();
        var home = new NavigationHistory(Location.Home).Current;

        // Act
        var visit = workspace.ResolveChildRoute(home, @"reading\Shared logs\Archive");

        // Assert
        Assert.AreEqual(archive, visit.Location);
        Assert.AreEqual("Home › reading › Shared logs › Archive", visit.NavigationPath(workspace.Name));
        Assert.IsTrue(visit.Origin!.Linked);
        Assert.AreEqual(category, visit.Origin.Origin!.Location);
    }

    /// <summary>
    /// A direct category route follows its containing categories back to Home or its containing folder.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void DestinationRouteFollowsCategoryParents(bool underHome)
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var root = underHome ? Location.Home : test.Root;
        var parent = workspace.Create(root, "Reading", ItemKind.Category).Destination();
        var child = workspace.Create(parent, "Archives", ItemKind.Category);
        var shortcut = workspace.CreateLink(root, child, "Read later");
        var history = new NavigationHistory(Location.Parse("category:unrelated"));
        var previous = history.Current;

        // Act
        history.Revisit(workspace.GetDestinationRoute(shortcut.Destination()));
        var visit = history.Current;
        history.Step(-1);
        var back = history.Current;
        history.Step(1);

        // Assert
        CollectionAssert.AreEqual(new[] { root, parent, child.Destination() },
            visit.GetRouteSteps(workspace.Name).Select(step => step.Visit.Location).ToArray());
        Assert.AreEqual("Archives", visit.GetRouteSteps(workspace.Name)[^1].Label);
        Assert.AreSame(previous, back);
        Assert.AreSame(visit, history.Current);
    }

    /// <summary>
    /// A direct folder route uses the target's physical address even when opened via a virtual shortcut.
    /// </summary>
    [TestMethod]
    public void DestinationRouteUsesPhysicalPathForFolderLinkTarget()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var folder = workspace.Create(test.Root, "Logs", ItemKind.Folder);
        var link = workspace.CreateLink(Location.Home, folder, "Shared logs");

        // Act
        var visit = workspace.GetDestinationRoute(link.Destination());

        // Assert
        Assert.AreEqual(folder.Destination(), visit.Location);
        Assert.AreEqual(folder.Path, visit.NavigationPath(workspace.Name));
        Assert.IsNull(visit.Origin);
    }

    /// <summary>
    /// A renamed target updates default link labels and preserves custom aliases and relationships.
    /// </summary>
    [TestMethod]
    public void RenamePreservesLinksAndRelationships()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var file = workspace.Create(test.Root, "list.txt", ItemKind.File);
        var category = workspace.Create(test.Root, "Reading", ItemKind.Category).Destination();
        var defaultLink = workspace.CreateLink(category, file);
        var alias = workspace.CreateLink(category, file, "Read tonight");
        workspace.SetRelation(defaultLink, alias, related: true);
        workspace.SetPin(alias, 2);

        // Act
        workspace.Rename(file, "reading.txt");
        var connections = workspace.Related(defaultLink);

        // Assert
        Assert.AreEqual("reading.txt", workspace.Find(defaultLink.Id)?.Name);
        Assert.AreEqual("Read tonight", workspace.Find(alias.Id)?.Name);
        Assert.AreEqual("reading.txt", workspace.Find(alias.Id)?.TargetName);
        Assert.AreEqual(alias.Id, connections.Single().Id);
        Assert.AreEqual(2, connections.Single().Pin);
    }

    /// <summary>
    /// Moving a native folder preserves descendant identities, usage, categories, and links.
    /// </summary>
    [TestMethod]
    public void MoveRebasesTrackedDescendantsAndCategories()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var source = workspace.Create(test.Root, "Source 📁", ItemKind.Folder);
        var destination = workspace.Create(test.Root, "Destination", ItemKind.Folder).Destination();
        var target = workspace.Create(source.Destination(), "log.txt", ItemKind.File);
        var category = workspace.Create(source.Destination(), "Logs", ItemKind.Category);
        var link = workspace.CreateLink(category.Destination(), target);
        workspace.RecordUse(target);

        // Act
        var moved = workspace.Transfer(source, destination, move: true);
        var child = workspace.GetItems(moved.Destination()).Single(item => item.IsFile);

        // Assert
        Assert.AreEqual(link.TargetId, child.Id);
        Assert.AreEqual(child.Path, workspace.Find(link.Id)?.Path);
        Assert.IsTrue(workspace.Parent(category.Destination())!.SameAs(moved.Destination()));
        Assert.AreEqual(1d, child.Usage, 0.001);
        Assert.IsFalse(Directory.Exists(source.Path));
    }

    /// <summary>
    /// Copied categories receive independent children while links retain their target identities.
    /// </summary>
    [TestMethod]
    public void CopyCategoryCreatesIndependentLinks()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var file = workspace.Create(test.Root, "notes.txt", ItemKind.File);
        var original = workspace.Create(test.Root, "Notes", ItemKind.Category);
        var link = workspace.CreateLink(original.Destination(), file);

        // Act
        var copy = workspace.Transfer(original, test.Root, move: false);
        var copiedLink = workspace.GetItems(copy.Destination()).Single();
        workspace.Rename(copiedLink, "Read later");

        // Assert
        Assert.AreNotEqual(original.Id, copy.Id);
        Assert.AreNotEqual(link.Id, copiedLink.Id);
        Assert.AreEqual(link.TargetId, copiedLink.TargetId);
        Assert.AreEqual("notes.txt", workspace.Find(link.Id)?.Name);
    }

    /// <summary>
    /// The copy operation used by F5 and drag-and-drop links native items into a category.
    /// </summary>
    [TestMethod]
    [DataRow(ItemKind.File, ItemKind.FileLink)]
    [DataRow(ItemKind.Folder, ItemKind.FolderLink)]
    public void CopyNativeItemIntoCategoryCreatesLink(ItemKind sourceKind, ItemKind linkKind)
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var item = workspace.Create(test.Root, "Source", sourceKind);
        var category = workspace.Create(Location.Home, "Destination", ItemKind.Category).Destination();

        // Act
        var link = workspace.Transfer(item, category, move: false);

        // Assert
        Assert.AreEqual(linkKind, link.Kind);
        Assert.IsFalse(link.Automatic);
        Assert.AreEqual(item.Path, link.Path);
        Assert.AreEqual(link.Id, workspace.GetItems(category).Single().Id);
        Assert.IsTrue(sourceKind == ItemKind.File ? File.Exists(item.Path) : Directory.Exists(item.Path));
    }

    /// <summary>
    /// A category deleted after opening a menu cannot receive a link.
    /// </summary>
    [TestMethod]
    public void CreateLinkRejectsDeletedCategory()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var item = workspace.Create(test.Root, "Source.txt", ItemKind.File);
        var category = workspace.Create(Location.Home, "Destination", ItemKind.Category);
        workspace.Remove(category);

        // Act and assert
        Assert.ThrowsExactly<IOException>(() => workspace.CreateLink(category.Destination(), item));
    }

    /// <summary>
    /// Usage in a nested folder ranks that folder and creates shortcuts to frequently used items.
    /// </summary>
    [TestMethod]
    public void DescendantUsagePromotesNativeItems()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var folder = workspace.Create(test.Root, "Logs", ItemKind.Folder);
        var target = workspace.Create(folder.Destination(), "latest.log", ItemKind.File);

        // Act
        workspace.RecordUse(folder);
        for (int index = 0; index < 3; index++) workspace.RecordUse(target);
        var items = workspace.GetItems(test.Root);

        // Assert
        Assert.AreEqual(4d, items.Single(item => item.Kind == ItemKind.Folder).Usage, 0.001);
        var automatic = items.Single(item => item.Automatic);
        Assert.AreEqual(ItemKind.FileLink, automatic.Kind);
        Assert.AreEqual(3d, automatic.Usage, 0.001);
    }

    /// <summary>
    /// Removing a manual or automatic file link preserves the target's usage, including use via the link.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RemovingFileLinkPreservesTargetUsage(bool automatic)
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var file = workspace.Create(test.Root, "notes.txt", ItemKind.File);
        var category = workspace.Create(Location.Home, "Reading", ItemKind.Category).Destination();
        workspace.RecordUse(file, weight: 3);
        var link = automatic ? workspace.GetItems(Location.Home).Single(item => item.Automatic) :
            workspace.CreateLink(category, file);
        workspace.RecordUse(link);

        // Act
        workspace.Remove(link);

        // Assert
        Assert.IsNull(workspace.Find(link.Id));
        Assert.IsTrue(File.Exists(file.Path));
        Assert.AreEqual(4d, workspace.GetItems(test.Root).Single(item => item.Kind == ItemKind.File).Usage);

        workspace.RecordUse(file);
        Assert.AreEqual(5d, workspace.GetItems(Location.Home).Single(item => item.Automatic).Usage);
    }

    /// <summary>
    /// Removing a manual or automatic folder link preserves the folder's and its descendants' usage.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RemovingFolderLinkPreservesTargetAndDescendantUsage(bool automatic)
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var folder = workspace.Create(test.Root, "Logs 📁", ItemKind.Folder);
        var neighbor = workspace.Create(test.Root, "Logs 📁 Backup", ItemKind.Folder);
        var child = workspace.Create(folder.Destination(), "latest.log", ItemKind.File);
        var category = workspace.Create(folder.Destination(), "Reading", ItemKind.Category);
        var nested = workspace.Create(category.Destination(), "Later", ItemKind.Category);
        var bookmarks = workspace.Create(Location.Home, "Bookmarks", ItemKind.Category).Destination();
        workspace.RecordUse(folder);
        workspace.RecordUse(neighbor);
        workspace.RecordUse(child);
        workspace.RecordUse(nested);
        var link = automatic ? workspace.GetItems(Location.Home).Single(item => item.Path == folder.Path) :
            workspace.CreateLink(bookmarks, folder);
        workspace.RecordUse(link);

        // Act
        workspace.Remove(link);

        // Assert
        Assert.IsNull(workspace.Find(link.Id));
        Assert.IsTrue(File.Exists(child.Path));
        var rootItems = workspace.GetItems(test.Root);
        Assert.AreEqual(4d, rootItems.Single(item => item.Path == folder.Path).Usage);
        Assert.AreEqual(1d, rootItems.Single(item => item.Path == neighbor.Path).Usage);
        Assert.AreEqual(1d, workspace.GetItems(folder.Destination()).Single(item => item.IsFile).Usage);
        Assert.AreEqual(1d, workspace.GetItems(category.Destination()).Single(item => item.Id == nested.Id).Usage);
    }

    /// <summary>
    /// Opening an externally moved folder reattaches the previous ID and its links.
    /// </summary>
    [TestMethod]
    public void SidecarRestoresExternallyMovedFolder()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        workspace.Settings.WriteFolderIds = true;
        var folder = workspace.Create(test.Root, "Old", ItemKind.Folder);
        var category = workspace.Create(test.Root, "Favorites", ItemKind.Category).Destination();
        var link = workspace.CreateLink(category, folder);
        workspace.RecordUse(folder);
        string replacement = Path.Combine(test.Root.Path!, "New");
        Directory.Move(folder.Path!, replacement);
        Assert.IsTrue(workspace.GetItems(category).Single().Missing);

        // Act
        workspace.GetItems(new Location(replacement));

        // Assert
        var restored = workspace.GetItems(category).Single();
        Assert.IsFalse(restored.Missing);
        Assert.AreEqual(link.TargetId, restored.TargetId);
        Assert.AreEqual("New", restored.Name);
        Assert.AreEqual(replacement, restored.Path);
    }

    /// <summary>
    /// Folder contents can suggest a replacement even when one entry was added after a move.
    /// </summary>
    [TestMethod]
    public void ContentSearchSuggestsChangedFolderForConfirmation()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var folder = workspace.Create(test.Root, "Old", ItemKind.Folder);
        workspace.Create(folder.Destination(), "first.txt", ItemKind.File);
        workspace.Create(folder.Destination(), "second.txt", ItemKind.File);
        workspace.RecordUse(folder);
        string replacement = Path.Combine(test.Root.Path!, "New");
        Directory.Move(folder.Path!, replacement);
        workspace.Create(new Location(replacement), "latest.txt", ItemKind.File);
        var missing = workspace.MissingItems(reconcile: true).Single();

        // Act
        var match = workspace.Search(missing);

        // Assert
        Assert.IsNotNull(match);
        Assert.AreEqual(replacement, match.Value.Path);
        Assert.IsFalse(match.Value.Identified);
        Assert.IsTrue(workspace.Find(missing.Id)!.Missing);
    }

    /// <summary>
    /// Category links resolve their target category's containing path for relative link display.
    /// </summary>
    [TestMethod]
    public void CategoryLinkResolvesTargetLocationPathForRelativeDisplay()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var alpha = workspace.Create(test.Root, "Alpha", ItemKind.Folder);
        var work = workspace.Create(alpha.Destination(), "Work", ItemKind.Category);
        var reports = workspace.Create(work.Destination(), "Reports", ItemKind.Category);
        workspace.CreateLink(test.Root, reports);

        var homeGroup = workspace.Create(Location.Home, "Group", ItemKind.Category);
        var homeTarget = workspace.Create(homeGroup.Destination(), "Targets", ItemKind.Category);
        workspace.CreateLink(Location.Home, homeTarget);

        // Act
        var rootCategoryLink = workspace.GetItems(test.Root)
            .Single(item => item.Kind == ItemKind.CategoryLink);
        var homeCategoryLink = workspace.GetItems(Location.Home)
            .Single(item => item.Kind == ItemKind.CategoryLink);

        // Assert
        Assert.AreEqual(@"Alpha\Work\Reports", NativePaths.GetRelativeLinkPath(test.Root, rootCategoryLink));
        Assert.AreEqual(@"Group\Targets", NativePaths.GetRelativeLinkPath(Location.Home, homeCategoryLink));
    }
}
