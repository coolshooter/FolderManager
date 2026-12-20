using FolderManager.Core;
using Microsoft.Data.Sqlite;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.IntegrationTests;

/// <summary>
/// Verifies ancestor shortcut promotion against real folders and persisted Usage.
/// </summary>
[TestClass]
public sealed class LinkPromotionTests
{
    /// <summary>
    /// Sole-child chains promote all the way up, including into the bypassed folders. An item exactly
    /// at the cutoff is excluded; a small increase can stop the shortcut at the branching folder.
    /// </summary>
    [TestMethod]
    public void CollapsesSoleChildChainsAndStopsWhenASecondChildQualifies()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var folders = new List<Location> { test.Root };
        foreach (string name in new[] { "A", "B", "C", "D", "E" })
        {
            folders.Add(workspace.Create(folders[^1], name, ItemKind.Folder).Destination());
        }

        var top = workspace.Create(folders[^1], "Top.txt", ItemKind.File);
        var borderline = workspace.Create(folders[^1], "Borderline.txt", ItemKind.File);

        // Act and assert
        workspace.RecordUse(top, weight: 4);
        workspace.RecordUse(borderline, weight: 1);
        foreach (var ancestor in folders.SkipLast(1))
        {
            CollectionAssert.AreEqual(new[] { top.Path }, GetPromotedPaths(workspace, ancestor));
        }

        workspace.RecordUse(borderline, weight: 0.1);
        foreach (var ancestor in folders.SkipLast(2))
        {
            CollectionAssert.AreEqual(new[] { folders[^1].Path }, GetPromotedPaths(workspace, ancestor));
        }

        CollectionAssert.AreEquivalent(new[] { top.Path, borderline.Path },
            GetPromotedPaths(workspace, folders[^2]));
        Assert.IsEmpty(GetPromotedPaths(workspace, folders[^1]));
    }

    /// <summary>
    /// Three frequent items are promoted separately, but a fourth blocks that branch above the folder.
    /// A pinned generated link and a manual link survive the change.
    /// </summary>
    [TestMethod]
    public void CrowdedFolderBlocksDeeperLinksAndKeepsPinnedAndManualLinks()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var parent = workspace.Create(test.Root, "A", ItemKind.Folder).Destination();
        var b = workspace.Create(parent, "B", ItemKind.Folder);
        var c = workspace.Create(b.Destination(), "C", ItemKind.Folder);
        var deep = workspace.Create(c.Destination(), "Deep.txt", ItemKind.File);
        var first = workspace.Create(b.Destination(), "First.txt", ItemKind.File);
        var second = workspace.Create(b.Destination(), "Second.txt", ItemKind.File);
        var fourth = workspace.Create(b.Destination(), "Fourth.txt", ItemKind.File);
        var bookmark = workspace.CreateLink(test.Root, fourth, "Bookmark");
        workspace.RecordUse(deep);
        workspace.RecordUse(first);
        workspace.RecordUse(second);
        CollectionAssert.AreEquivalent(new[] { deep.Path, first.Path, second.Path },
            GetPromotedPaths(workspace, parent));
        var pinned = workspace.GetItems(parent).Single(item => item.Automatic && item.Path == first.Path);
        var stale = workspace.GetItems(parent).Single(item => item.Automatic && item.Path == deep.Path);
        workspace.SetPin(pinned, 1);

        // Act
        workspace.RecordUse(fourth);

        // Assert
        CollectionAssert.AreEqual(new[] { b.Path }, GetPromotedPaths(workspace, test.Root));
        CollectionAssert.AreEqual(new[] { first.Path }, GetPromotedPaths(workspace, parent));
        CollectionAssert.AreEqual(new[] { deep.Path }, GetPromotedPaths(workspace, b.Destination()));
        Assert.IsNotNull(workspace.Find(stale.Id));
        Assert.IsTrue(workspace.GetItems(test.Root).Any(item => item.Id == bookmark.Id && !item.Automatic));

        workspace.Settings.HideHomeAutomaticLinks = true;
        Assert.IsTrue(workspace.QuickAccessFavorites().Any(item => item.Path == b.Path));
        Assert.IsFalse(workspace.QuickAccessFavorites().Any(item => item.Path == second.Path));

        workspace.ResetUsage(fourth);
        var restored = workspace.GetItems(parent).Single(item => item.Automatic && item.Path == deep.Path);
        Assert.AreEqual(stale.Id, restored.Id);
    }

    /// <summary>
    /// Settings can introduce previously ineligible links using already recorded Usage.
    /// </summary>
    [TestMethod]
    public void RebuildAppliesBothPreferencesToStoredUsage()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var folder = workspace.Create(test.Root, "A", ItemKind.Folder).Destination();
        var first = workspace.Create(folder, "First.txt", ItemKind.File);
        var second = workspace.Create(folder, "Second.txt", ItemKind.File);
        workspace.Settings.FrequentItemsPerFolderLimit = 1;
        workspace.RecordUse(first, weight: 4);
        workspace.RecordUse(second, weight: 2);
        Assert.IsEmpty(GetPromotedPaths(workspace, test.Root));

        // Act and assert
        workspace.Settings.FrequentItemUsagePercent = 50;
        workspace.RefreshPromotedLinks();
        CollectionAssert.AreEqual(new[] { first.Path }, GetPromotedPaths(workspace, test.Root));

        workspace.Settings.FrequentItemUsagePercent = 25;
        workspace.Settings.FrequentItemsPerFolderLimit = 2;
        workspace.RefreshPromotedLinks();
        CollectionAssert.AreEquivalent(new[] { first.Path, second.Path }, GetPromotedPaths(workspace, test.Root));
    }

    /// <summary>
    /// Upgrading creates links for previously recorded Usage and runs once per workspace.
    /// </summary>
    [TestMethod]
    public void UpgradePromotesStoredUsageOnce()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var folder = workspace.Create(test.Root, "A", ItemKind.Folder).Destination();
        var file = workspace.Create(folder, "File.txt", ItemKind.File);
        workspace.Settings.OtherAutomaticLinkLimit = 0;
        workspace.RecordUse(file);
        workspace.Settings.OtherAutomaticLinkLimit = 5;

        // Act and assert
        workspace.UpgradePromotedLinks();
        var link = workspace.GetItems(test.Root).Single(item => item.Automatic);
        Assert.AreEqual(file.Path, link.Path);

        workspace.Remove(link);
        workspace.UpgradePromotedLinks();
        Assert.IsEmpty(GetPromotedPaths(workspace, test.Root));
    }

    /// <summary>
    /// The cutoff compares time-decayed Usage and opening a shortcut counts only once for its target.
    /// </summary>
    [TestMethod]
    public void PromotionUsesDecayedTargetUsage()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var folder = workspace.Create(test.Root, "A", ItemKind.Folder).Destination();
        var older = workspace.Create(folder, "Older.txt", ItemKind.File);
        var recent = workspace.Create(folder, "Recent.txt", ItemKind.File);
        workspace.RecordUse(older, weight: 10);
        using (var db = new SqliteConnection($"Data Source={test.Database}"))
        {
            db.Open();
            using var ageUsage = db.CreateCommand();
            ageUsage.CommandText = "UPDATE usage SET day = day - 365";
            ageUsage.ExecuteNonQuery();
        }

        // Act
        workspace.RecordUse(recent, weight: 3);
        var shortcut = workspace.GetItems(test.Root).Single(item => item.Automatic && item.Path == recent.Path);
        workspace.RecordUse(shortcut);

        // Assert
        CollectionAssert.AreEqual(new[] { recent.Path }, GetPromotedPaths(workspace, test.Root));
        var olderShortcut = workspace.GetItems(Location.Home).Single(item => item.Path == older.Path);
        workspace.RecordUse(olderShortcut, weight: 0.1);
        CollectionAssert.AreEquivalent(new[] { older.Path, recent.Path }, GetPromotedPaths(workspace, test.Root));
    }

    /// <summary>
    /// Moving a used file changes both branches and clears the old ancestor's eligibility for it.
    /// </summary>
    [TestMethod]
    public void MoveReevaluatesOldAndNewAncestorBranches()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var a = workspace.Create(test.Root, "A", ItemKind.Folder).Destination();
        var b = workspace.Create(test.Root, "B", ItemKind.Folder).Destination();
        var origin = workspace.Create(a, "Origin", ItemKind.Folder).Destination();
        var destination = workspace.Create(b, "Destination", ItemKind.Folder).Destination();
        var top = workspace.Create(origin, "Top.txt", ItemKind.File);
        var lower = workspace.Create(origin, "Lower.txt", ItemKind.File);
        workspace.RecordUse(top, weight: 4);
        workspace.RecordUse(lower);

        // Act
        var moved = workspace.Transfer(top, destination, move: true);

        // Assert
        CollectionAssert.AreEqual(new[] { lower.Path }, GetPromotedPaths(workspace, a));
        CollectionAssert.AreEqual(new[] { moved.Path }, GetPromotedPaths(workspace, b));
        CollectionAssert.AreEquivalent(new[] { lower.Path, moved.Path }, GetPromotedPaths(workspace, test.Root));
    }

    private static string?[] GetPromotedPaths(Workspace workspace, Location location) =>
        workspace.GetItems(location).Where(item => item.Automatic).Select(item => item.Path).ToArray();
}
