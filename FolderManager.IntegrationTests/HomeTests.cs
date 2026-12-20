using Microsoft.Data.Sqlite;
using FolderManager.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.IntegrationTests;

/// <summary>
/// Tests the built-in Home page and its usage-based shortcuts.
/// </summary>
[TestClass]
public sealed class HomeTests
{
    /// <summary>
    /// Blank Home preferences persist, and the virtual page supports category creation.
    /// </summary>
    [TestMethod]
    public void HomeStartsEmptyAndCanHoldCategories()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        string settingsFile = Path.Combine(test.Root.Path!, "settings.json");

        // Act
        workspace.Settings.Save(settingsFile);
        var settings = AppSettings.Load(settingsFile);
        var home = Location.Parse("home:");
        var initial = workspace.GetItems(home);
        var category = workspace.Create(home, "Projects", ItemKind.Category);
        workspace.RecordUse(category);

        // Assert
        Assert.AreEqual("", settings.Home);
        Assert.AreEqual(15, settings.HomeAutomaticLinkLimit);
        Assert.AreEqual(5, settings.OtherAutomaticLinkLimit);
        Assert.IsTrue(workspace.Exists(home));
        Assert.IsNull(workspace.Parent(home));
        Assert.IsEmpty(initial);
        Assert.AreEqual(category.Id, workspace.GetItems(home).Single().Id);
        Assert.AreEqual(home, workspace.Parent(category.Destination()));
    }

    /// <summary>
    /// Visits produce one shortcut per target, ranked by decayed usage and capped independently.
    /// </summary>
    [TestMethod]
    public void HomeRanksVisitsAndCapsAutomaticLinks()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var home = Location.Home;
        var older = workspace.Create(test.Root, "Older", ItemKind.Folder);
        var recent = workspace.Create(test.Root, "Recent", ItemKind.Folder);
        workspace.Create(home, "Projects", ItemKind.Category);
        workspace.RecordUse(older, weight: 5);
        using var db = new SqliteConnection($"Data Source={test.Database}");
        db.Open();
        using var ageUsage = db.CreateCommand();
        ageUsage.CommandText = "UPDATE usage SET day=day-365";
        ageUsage.ExecuteNonQuery();

        // Act
        workspace.RecordUse(recent);
        var recentLink = workspace.GetItems(home).Single(item => item.Path == recent.Path);
        workspace.RecordUse(recentLink);
        var entries = workspace.GetItems(home);
        workspace.Settings.HomeAutomaticLinkLimit = 1;
        var capped = ItemList.Build(entries, SortMode.Usage, "", workspace.Settings, home: true);
        var filtered = ItemList.Build(entries, SortMode.Usage, "Older", workspace.Settings, home: true);

        // Assert
        Assert.AreEqual(2, entries.Count(item => item.Automatic));
        Assert.AreEqual(2d, entries.Single(item => item.Id == recentLink.Id).Usage, 0.001);
        Assert.AreEqual(0.5, entries.Single(item => item.Path == older.Path).Usage, 0.001);
        CollectionAssert.AreEqual(new[] { "Projects", "Recent" }, capped.Items.Select(item => item.Name).ToArray());
        Assert.IsEmpty(filtered.Items);
    }

    /// <summary>
    /// Quick Access applies separate limits after ranking and deduplicating destinations.
    /// </summary>
    [TestMethod]
    [DataRow(3, 3)]
    [DataRow(0, 4)]
    [DataRow(1, 0)]
    [DataRow(0, 0)]
    public void QuickAccessShowsDistinctFavoritesWithinEachLimit(int categoryLimit, int folderLimit)
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var projects = workspace.Create(Location.Home, "Projects", ItemKind.Category);
        var archive = workspace.Create(Location.Home, "Archive", ItemKind.Category);
        var misc = workspace.Create(Location.Home, "Misc", ItemKind.Category);
        var alias = workspace.CreateLink(test.Root, projects, "Project shortcut");
        var first = workspace.Create(test.Root, "First", ItemKind.Folder);
        var second = workspace.Create(test.Root, "Second", ItemKind.Folder);
        var third = workspace.Create(test.Root, "Third", ItemKind.Folder);
        var fourth = workspace.Create(test.Root, "Fourth", ItemKind.Folder);
        workspace.Settings.OtherAutomaticLinkLimit = 0;
        workspace.RecordUse(alias, weight: 3);
        workspace.RecordUse(archive, weight: 2);
        workspace.RecordUse(misc);
        workspace.RecordUse(first, weight: 4);
        workspace.RecordUse(second, weight: 3);
        workspace.RecordUse(third, weight: 2);
        workspace.RecordUse(fourth);
        workspace.CreateLink(archive.Destination(), first, "First shortcut");
        workspace.Settings.QuickAccessCategoryLimit = categoryLimit;
        workspace.Settings.QuickAccessFolderLimit = folderLimit;

        // Act
        var favorites = workspace.QuickAccessFavorites();

        // Assert
        var expected = new[] { projects.Destination(), archive.Destination(), misc.Destination() }
            .Take(categoryLimit).Concat(new[] { first.Destination(), second.Destination(), third.Destination(),
                fourth.Destination() }.Take(folderLimit));
        CollectionAssert.AreEqual(expected.ToArray(), favorites.Select(item => item.Destination()).ToArray());
    }

    /// <summary>
    /// Quick Access excludes automatic links from hidden scopes while keeping other sources eligible.
    /// </summary>
    [TestMethod]
    public void QuickAccessUsesAutomaticLinkVisibilityBySource()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var parent = workspace.Create(test.Root, "Parent", ItemKind.Folder);
        var promoted = workspace.Create(parent.Destination(), "Promoted", ItemKind.Folder);
        var homeOnly = workspace.Create(test.Root, "Home only", ItemKind.Folder);
        workspace.RecordUse(promoted, weight: 3);
        workspace.RecordUse(homeOnly);

        // Act
        workspace.Settings.HideHomeAutomaticLinks = true;
        var homeHidden = workspace.QuickAccessFavorites();
        workspace.Settings.HideOtherAutomaticLinks = true;
        var bothHidden = workspace.QuickAccessFavorites();
        workspace.Settings.HideHomeAutomaticLinks = false;
        var othersHidden = workspace.QuickAccessFavorites();

        // Assert
        Assert.IsTrue(homeHidden.Any(item => item.Destination() == promoted.Destination()));
        Assert.IsTrue(homeHidden.All(item => !item.IsStoredOnHome));
        Assert.IsEmpty(bothHidden);
        Assert.IsTrue(othersHidden.All(item => item.IsStoredOnHome));
        Assert.IsTrue(othersHidden.Any(item => item.Destination() == homeOnly.Destination()));
    }

    /// <summary>
    /// File suggestions rank existing automatic targets once each and have their own limit.
    /// </summary>
    [TestMethod]
    public void QuickAccessRanksOnlyExistingAutomaticFileLinks()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        var first = workspace.Create(test.Root, "First.txt", ItemKind.File);
        var second = workspace.Create(test.Root, "Second.txt", ItemKind.File);
        var missing = workspace.Create(test.Root, "Missing.txt", ItemKind.File);
        var category = workspace.Create(Location.Home, "Category", ItemKind.Category);
        var manual = workspace.CreateLink(category.Destination(), first, "Manual");
        workspace.RecordUse(manual, weight: 3);
        workspace.RecordUse(second);
        workspace.RecordUse(missing, weight: 5);
        File.Delete(missing.Path!);
        workspace.Settings.QuickAccessFileLimit = 1;

        // Act
        var capped = workspace.QuickAccessFavorites().Where(item => item.IsFile).ToArray();
        workspace.Settings.QuickAccessFileLimit = 3;
        var expanded = workspace.QuickAccessFavorites().Where(item => item.IsFile).ToArray();
        workspace.Settings.HideHomeAutomaticLinks = true;
        workspace.Settings.HideOtherAutomaticLinks = true;
        var hidden = workspace.QuickAccessFavorites();

        // Assert
        Assert.AreEqual(first.Path, capped.Single().Path);
        CollectionAssert.AreEqual(new[] { first.Path, second.Path }, expanded.Select(item => item.Path).ToArray());
        Assert.IsTrue(expanded.All(item => item.Kind == ItemKind.FileLink && item.Automatic));
        Assert.IsFalse(hidden.Any(item => item.IsFile));
    }
}
