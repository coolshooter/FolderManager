using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.Core.Tests;

/// <summary>
/// Verifies the automatic-link display preference with synthetic items and settings.
/// </summary>
[TestClass]
public sealed class AutomaticLinkVisibilityTests
{
    /// <summary>
    /// Hiding automatic links removes them from the list and counts, including when pinned.
    /// </summary>
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void HideAutomaticLinksAppliesOnlyToItsLocation(bool home, bool hideOnHome)
    {
        // Arrange
        WorkspaceItem[] items =
        [
            new("manual", "Manual", ItemKind.FolderLink, null, TargetId: "one"),
            new("automatic", "Automatic", ItemKind.FolderLink, null, TargetId: "two", Automatic: true, Usage: 2),
            new("pinned", "Pinned", ItemKind.FileLink, null, TargetId: "three", Pin: 2, Automatic: true)
        ];
        var settings = new AppSettings
        {
            HideHomeAutomaticLinks = hideOnHome,
            HideOtherAutomaticLinks = !hideOnHome
        };

        // Act
        var list = ItemList.Build(items, SortMode.Usage, "", settings, home);

        // Assert
        string[] expected = home == hideOnHome ? ["manual"] : ["automatic", "manual", "pinned"];
        CollectionAssert.AreEqual(expected, list.Items.Select(item => item.Id).ToArray());
        Assert.AreEqual(expected.Length, list.Total);
    }

    /// <summary>
    /// Older preferences leave automatic links visible and the new preference survives serialization.
    /// </summary>
    [TestMethod]
    public void HideAutomaticLinksDefaultsOffAndRoundTrips()
    {
        var defaults = JsonSerializer.Deserialize<AppSettings>("{}")!;
        var saved = JsonSerializer.Serialize(defaults with { HideHomeAutomaticLinks = true });
        var restored = JsonSerializer.Deserialize<AppSettings>(saved)!;

        Assert.IsFalse(defaults.HideHomeAutomaticLinks);
        Assert.IsFalse(defaults.HideOtherAutomaticLinks);
        Assert.IsTrue(restored.HideHomeAutomaticLinks);
        Assert.IsFalse(restored.HideOtherAutomaticLinks);
    }

    /// <summary>
    /// Each location uses its own default limit and a zero cap still retains pinned and manual links.
    /// </summary>
    [TestMethod]
    [DataRow(true, 15)]
    [DataRow(false, 5)]
    public void AutomaticLinkLimitsApplyIndependently(bool home, int defaultCap)
    {
        // Arrange
        var settings = new AppSettings();
        var items = Enumerable.Range(1, 20).Select(index => new WorkspaceItem(index.ToString(),
            $"Link {index}", ItemKind.FolderLink, null, TargetId: $"target{index}", Automatic: true,
            Usage: index)).Append(new("pinned", "Pinned", ItemKind.FolderLink, null, TargetId: "pin",
            Pin: 1, Automatic: true)).Append(new("manual", "Manual", ItemKind.FolderLink, null,
            TargetId: "other")).ToArray();

        // Act
        var byDefault = ItemList.Build(items, SortMode.Usage, "", settings, home);
        var homeDisabled = settings with { HomeAutomaticLinkLimit = 0 };
        var otherDisabled = settings with { OtherAutomaticLinkLimit = 0 };
        var sameScopeDisabled = ItemList.Build(items, SortMode.Usage, "", home ? homeDisabled : otherDisabled,
            home);
        var differentScopeDisabled = ItemList.Build(items, SortMode.Usage, "",
            home ? otherDisabled : homeDisabled, home);

        // Assert
        Assert.HasCount(defaultCap + 1, byDefault.Items);
        CollectionAssert.AreEquivalent(new[] { "pinned", "manual" },
            sameScopeDisabled.Items.Select(item => item.Id).ToArray());
        CollectionAssert.AreEqual(byDefault.Items.ToArray(), differentScopeDisabled.Items.ToArray());
    }
}
