using FolderManager.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.IntegrationTests;

/// <summary>
/// Tests persisted workspace preferences.
/// </summary>
[TestClass]
public sealed class AppSettingsTests
{
    /// <summary>
    /// Older preferences default to 25 percent and three separate targets, and both settings persist.
    /// </summary>
    [TestMethod]
    public void PromotionPreferencesDefaultAndPersist()
    {
        // Arrange
        using var test = new TestWorkspace();
        string file = Path.Combine(test.Root.Path!, "settings.json");
        File.WriteAllText(file, "{}");

        // Act
        var defaults = AppSettings.Load(file);
        (defaults with { FrequentItemUsagePercent = 40, FrequentItemsPerFolderLimit = 7 }).Save(file);
        var restored = AppSettings.Load(file);

        // Assert
        Assert.AreEqual(25, defaults.FrequentItemUsagePercent);
        Assert.AreEqual(3, defaults.FrequentItemsPerFolderLimit);
        Assert.AreEqual(40, restored.FrequentItemUsagePercent);
        Assert.AreEqual(7, restored.FrequentItemsPerFolderLimit);
    }

    /// <summary>
    /// The old default becomes the split defaults, while custom limits and hide preferences carry over.
    /// </summary>
    [TestMethod]
    [DataRow(15, 5)]
    [DataRow(8, 8)]
    [DataRow(0, 0)]
    public void LegacyAutomaticLinkPreferencesUpgradeAndSaveIndependently(int oldLimit, int otherLimit)
    {
        // Arrange
        using var test = new TestWorkspace();
        string file = Path.Combine(test.Root.Path!, "settings.json");
        File.WriteAllText(file, $$"""{"AutomaticLinkLimit":{{oldLimit}},"HideAutomaticLinks":true}""");

        // Act
        var previous = AppSettings.Load(file);
        (previous with { HideHomeAutomaticLinks = false, HomeAutomaticLinkLimit = 20 }).Save(file);
        var updated = AppSettings.Load(file);

        // Assert
        Assert.AreEqual(oldLimit, previous.HomeAutomaticLinkLimit);
        Assert.AreEqual(otherLimit, previous.OtherAutomaticLinkLimit);
        Assert.IsTrue(previous.HideHomeAutomaticLinks);
        Assert.IsTrue(previous.HideOtherAutomaticLinks);
        Assert.AreEqual(20, updated.HomeAutomaticLinkLimit);
        Assert.AreEqual(otherLimit, updated.OtherAutomaticLinkLimit);
        Assert.IsFalse(updated.HideHomeAutomaticLinks);
        Assert.IsTrue(updated.HideOtherAutomaticLinks);
    }

    /// <summary>
    /// Older settings show only Location, and each bar's visibility persists independently.
    /// </summary>
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void AddressBarVisibilityDefaultsAndPersistsIndependently(bool showRoute, bool showLocation)
    {
        // Arrange
        using var test = new TestWorkspace();
        string file = Path.Combine(test.Root.Path!, "settings.json");
        File.WriteAllText(file, "{}");

        // Act
        var previous = AppSettings.Load(file);
        (previous with { ShowNavigationRouteBar = showRoute, ShowLocationAddressBar = showLocation }).Save(file);
        var updated = AppSettings.Load(file);

        // Assert
        Assert.IsFalse(previous.ShowNavigationRouteBar);
        Assert.IsTrue(previous.ShowLocationAddressBar);
        Assert.AreEqual(showRoute, updated.ShowNavigationRouteBar);
        Assert.AreEqual(showLocation, updated.ShowLocationAddressBar);
    }

    /// <summary>
    /// Older settings use default suggestion limits and opt-in shortcuts; both kinds of preferences persist.
    /// </summary>
    [TestMethod]
    [DataRow(true, false, false)]
    [DataRow(false, true, false)]
    [DataRow(false, false, true)]
    public void QuickAccessPreferencesDefaultAndPersist(bool documents, bool downloads, bool desktop)
    {
        // Arrange
        using var test = new TestWorkspace();
        string file = Path.Combine(test.Root.Path!, "settings.json");
        File.WriteAllText(file, """{"QuickAccess":{"Custom":"home:"}}""");

        // Act
        var previous = AppSettings.Load(file);
        (previous with
        {
            ShowDocumentsInQuickAccess = documents,
            ShowDownloadsInQuickAccess = downloads,
            ShowDesktopInQuickAccess = desktop,
            QuickAccessCategoryLimit = 0,
            QuickAccessFolderLimit = 7,
            QuickAccessFileLimit = 4
        }).Save(file);
        var updated = AppSettings.Load(file);

        // Assert
        Assert.IsFalse(previous.ShowDocumentsInQuickAccess);
        Assert.IsFalse(previous.ShowDownloadsInQuickAccess);
        Assert.IsFalse(previous.ShowDesktopInQuickAccess);
        Assert.AreEqual(3, previous.QuickAccessCategoryLimit);
        Assert.AreEqual(3, previous.QuickAccessFolderLimit);
        Assert.AreEqual(3, previous.QuickAccessFileLimit);
        Assert.AreEqual(documents, updated.ShowDocumentsInQuickAccess);
        Assert.AreEqual(downloads, updated.ShowDownloadsInQuickAccess);
        Assert.AreEqual(desktop, updated.ShowDesktopInQuickAccess);
        Assert.AreEqual(0, updated.QuickAccessCategoryLimit);
        Assert.AreEqual(7, updated.QuickAccessFolderLimit);
        Assert.AreEqual(4, updated.QuickAccessFileLimit);
        Assert.AreEqual("home:", updated.QuickAccess["Custom"]);
    }

    /// <summary>
    /// Relative link paths default to enabled when absent from older settings and persist changes.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RelativeLinkPathsPreferenceDefaultsOnAndPersists(bool enabled)
    {
        // Arrange
        using var test = new TestWorkspace();
        string file = Path.Combine(test.Root.Path!, "settings.json");
        File.WriteAllText(file, "{}");

        // Act
        var previous = AppSettings.Load(file);
        (previous with { ShowRelativeLinkPaths = enabled }).Save(file);
        var updated = AppSettings.Load(file);

        // Assert
        Assert.IsTrue(previous.ShowRelativeLinkPaths);
        Assert.AreEqual(enabled, updated.ShowRelativeLinkPaths);
    }
}
