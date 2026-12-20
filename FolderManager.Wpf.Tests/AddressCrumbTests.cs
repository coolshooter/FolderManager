using FolderManager.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.Wpf.Tests;

/// <summary>
/// Checks editable breadcrumb text using synthetic locations.
/// </summary>
[TestClass]
public sealed class AddressCrumbTests
{
    /// <summary>
    /// A virtual location has no physical trail to show in its address editor.
    /// </summary>
    [TestMethod]
    public void FormatTrailReturnsEmptyTextForNoCrumbs()
    {
        Assert.AreEqual("", AddressCrumb.FormatTrail([]));
    }

    /// <summary>
    /// A mixed route keeps virtual names and joins the drive root without duplicating its backslash.
    /// </summary>
    [TestMethod]
    public void FormatTrailKeepsCategoryAndLinkNames()
    {
        AddressCrumb[] trail =
        [
            new(@"X:\", new Location(@"X:\")),
            new("Reading", new Location(null, "category-id")),
            new("My logs", new Location(@"Y:\Logs"))
        ];

        Assert.AreEqual(@"X:\Reading\My logs", AddressCrumb.FormatTrail(trail));
        Assert.AreEqual(@"X:\", AddressCrumb.FormatTrail(trail.Take(1)));
    }

    /// <summary>
    /// Editing the suffix resolves from the last matching breadcrumb at a segment boundary.
    /// </summary>
    [TestMethod]
    public void MatchTrailFindsTheLongestCompletePrefix()
    {
        var home = new AddressCrumb("Home", Location.Home);
        var reading = new AddressCrumb("Reading", new Location(null, "category-id"));
        AddressCrumb[] trail = [home, reading];

        Assert.AreEqual((reading, "Later"), AddressCrumb.MatchTrail(@"Home\reading\Later", trail));
        Assert.AreEqual((reading, ""), AddressCrumb.MatchTrail(@"Home\Reading\", trail));
        Assert.AreEqual((home, "Reading list"), AddressCrumb.MatchTrail(@"Home\Reading list", trail));
    }
}
