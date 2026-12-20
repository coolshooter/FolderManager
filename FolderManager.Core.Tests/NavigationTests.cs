using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.Core.Tests;

/// <summary>
/// Verifies pane-history semantics and item visibility rules.
/// </summary>
[TestClass]
public sealed class NavigationTests
{
    /// <summary>
    /// Opening a link retains its origin even after a history round trip.
    /// </summary>
    [TestMethod]
    public void UpReturnsToOriginAfterBackAndForward()
    {
        // Arrange
        var start = Location.Parse("category:alpha");
        var history = new NavigationHistory(start);
        var linkedLocation = Location.Parse("category:beta");

        // Act
        history.Push(linkedLocation, history.Current, linked: true);
        history.Step(-1);
        history.Step(1);
        history.UpToOrigin();

        // Assert
        Assert.AreEqual(start, history.Current.Location);
        Assert.IsFalse(history.Current.Linked);
        Assert.IsTrue(history.CanBack);
    }

    /// <summary>
    /// The route follows the user's labels while history retains the actual destinations.
    /// </summary>
    [TestMethod]
    public void NavigationPathPreservesChoicesThroughLinksAndSkippedLevels()
    {
        // Arrange
        var history = new NavigationHistory(Location.Home);
        var category = Location.Parse("category:reports");
        var skipped = Location.Parse("category:current");
        var folder = new Location(@"C:\Archive\Reports");

        // Act
        history.Push(category, history.Current, skipped: [skipped], openedLabel: "Current work");
        history.Push(folder, history.Current, linked: true, openedLabel: "Shared reports");
        history.Step(-1);
        var back = history.Current;
        history.Step(1);
        var forward = history.Current;
        history.UpToOrigin();

        // Assert
        Assert.AreEqual(folder, forward.Location);
        Assert.AreEqual("Home › Current work › Shared reports", forward.NavigationPath(Name));
        Assert.AreEqual("Home › Current work", back.NavigationPath(Name));
        Assert.AreEqual(back.NavigationPath(Name), history.Current.NavigationPath(Name));

        static string Name(Location location) => location.IsHome ? "Home" : location.Address;
    }

    /// <summary>
    /// Selecting a route step restores the saved destination, link context, and skipped levels.
    /// </summary>
    [TestMethod]
    public void RevisitRestoresRouteStepAndKeepsBackAndForward()
    {
        // Arrange
        var history = new NavigationHistory(Location.Home);
        var opened = Location.Parse("category:shortcut-target");
        var destination = Location.Parse("category:preferred-branch");
        history.Push(destination, history.Current, linked: true, skipped: [opened], openedLabel: "Work shortcut");
        history.Push(new Location(@"C:\Archive\Reports"), history.Current, openedLabel: "Reports");
        var previous = history.Current;
        var steps = previous.GetRouteSteps(location => location.Address);

        // Act
        history.Revisit(steps[1].Visit);
        var revisited = history.Current;
        history.Step(-1);
        var back = history.Current;
        history.Step(1);

        // Assert
        CollectionAssert.AreEqual(new[] { Location.Home.Address, "Work shortcut", "Reports" },
            steps.Select(step => step.Label).ToArray());
        Assert.AreEqual(destination, revisited.Location);
        Assert.AreEqual(Location.Home, revisited.Origin!.Location);
        Assert.IsTrue(revisited.Linked);
        Assert.AreEqual(opened, revisited.Skipped.Single());
        Assert.AreEqual("Work shortcut", revisited.OpenedLabel);
        Assert.AreSame(previous, back);
        Assert.AreSame(revisited, history.Current);
    }

    /// <summary>
    /// Direct navigation starts the route at the full filesystem address.
    /// </summary>
    [TestMethod]
    public void DirectNavigationStartsANewPath()
    {
        // Arrange
        var history = new NavigationHistory(Location.Home);
        var direct = new Location(@"C:\Archive\Reports");

        // Act
        history.Push(direct);

        // Assert
        Assert.AreEqual(direct.Path, history.Current.NavigationPath(location => location.Address));
    }

    /// <summary>
    /// A saved route restores link labels, skipped levels, and Up without restoring browser history.
    /// </summary>
    [TestMethod]
    public void SavedRouteRestoresCurrentVisit()
    {
        // Arrange
        var skipped = new Location(null, "reading");
        var folder = new Location(@"X:\Logs");
        var original = new NavigationHistory(Location.Home);
        original.Push(folder, original.Current, linked: true, skipped: [skipped], openedLabel: "My logs");
        var saved = new AppSettings { LeftAddress = folder.Address, LeftRoute = original.CaptureRoute() };
        var json = System.Text.Json.JsonSerializer.Serialize(saved);
        var restored = new NavigationHistory(folder);

        // Act
        var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json)!;
        restored.RestoreInitialRoute(settings.LeftRoute);
        var current = restored.Current;
        bool hadBackHistory = restored.CanBack;
        restored.UpToOrigin();

        // Assert
        Assert.AreEqual(folder, current.Location);
        Assert.AreEqual("My logs", current.OpenedLabel);
        Assert.IsTrue(current.Linked);
        Assert.AreEqual(skipped, current.Skipped.Single());
        Assert.IsFalse(hadBackHistory);
        Assert.AreEqual(Location.Home, restored.Current.Location);
    }

    /// <summary>
    /// A saved route cannot override the location chosen for startup.
    /// </summary>
    [TestMethod]
    public void SavedRouteDoesNotOverrideStartupLocation()
    {
        // Arrange
        var history = new NavigationHistory(Location.Home);
        var saved = new NavigationHistory(new Location(@"X:\Unavailable"));

        // Act
        history.RestoreInitialRoute(saved.CaptureRoute());

        // Assert
        Assert.AreEqual(Location.Home, history.Current.Location);
        Assert.IsNull(history.Current.Origin);
    }

    /// <summary>
    /// Pinned entries survive the automatic-link cap, and filtering can reveal hidden shortcuts.
    /// </summary>
    [TestMethod]
    public void PinningAndFilteringAreIndependentOfCaps()
    {
        // Arrange
        WorkspaceItem[] rows =
        [
            new("1", "Most used", ItemKind.FolderLink, null, Automatic: true, Usage: 9),
            new("2", "Second", ItemKind.FolderLink, null, Automatic: true, Usage: 6),
            new("3", "Pinned", ItemKind.FolderLink, null, Pin: 2, Automatic: true),
        ];
        var settings = new AppSettings { OtherAutomaticLinkLimit = 1 };

        // Act
        var limited = ItemList.Build(rows, SortMode.Usage, "", settings);
        var filtered = ItemList.Build(rows, SortMode.Usage, "Second", settings);

        // Assert
        Assert.AreEqual("Pinned", limited.Items.Single().Name);
        Assert.AreEqual("Second", filtered.Items.Single().Name);
    }
}
