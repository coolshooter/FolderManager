using FolderManager.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.Wpf.Tests;

/// <summary>
/// Tests pane selection logic without opening a window.
/// </summary>
[TestClass]
public sealed class PaneViewTests
{
    /// <summary>
    /// Deletion follows the original display order, skipping rows that are no longer visible.
    /// </summary>
    [TestMethod]
    [DataRow("A", "BCD", "B")]
    [DataRow("B", "DAC", "C")]
    [DataRow("D", "ABC", "C")]
    [DataRow("BC", "AD", "D")]
    [DataRow("BD", "AC", "C")]
    [DataRow("B", "AD", "D")]
    [DataRow("ABCD", "", null)]
    [DataRow("ABCD", "E", "E")]
    [DataRow("BC", "AcD", null)]
    public void DeleteSelectsSurvivingNeighbor(string selected, string refreshed, string? expected)
    {
        // Arrange
        string[] previousOrder = ["A", "B", "C", "D"];
        var selectedKeys = selected.Select(key => key.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var currentOrder = refreshed.Select(key => key.ToString()).ToArray();

        // Act
        var next = PaneView.GetNextItemKeyAfterRemoval(previousOrder, selectedKeys, currentOrder);

        // Assert
        Assert.AreEqual(expected, next);
    }

    /// <summary>
    /// An external drop uses the folder or category destination, including through a link.
    /// </summary>
    [TestMethod]
    [DataRow(ItemKind.Folder, @"C:\Destination", null, null)]
    [DataRow(ItemKind.FolderLink, @"C:\Destination", "folder-id", null)]
    [DataRow(ItemKind.Category, null, null, "row-id")]
    [DataRow(ItemKind.CategoryLink, null, "category-id", "category-id")]
    public void FileDropUsesRowDestination(ItemKind kind, string? path, string? targetId, string? categoryId)
    {
        var item = new WorkspaceItem("row-id", "Destination", kind, path, targetId);
        var row = new PaneRow(item.Name, "", item);

        var target = PaneView.GetFileDropTarget(row, Location.Home);

        Assert.AreEqual(new Location(path, categoryId), target);
    }

    /// <summary>
    /// Files, related rows, and empty space use the current location, but missing targets reject a drop.
    /// </summary>
    [TestMethod]
    public void FileDropHandlesNonDestinationRowsAndMissingTargets()
    {
        var location = new Location(@"C:\Current");
        var file = new WorkspaceItem(null, "Notes.txt", ItemKind.File, @"C:\Current\Notes.txt");
        var folder = new WorkspaceItem(null, "Folder", ItemKind.Folder, @"C:\Folder");

        Assert.AreEqual(location, PaneView.GetFileDropTarget(null, location));
        Assert.AreEqual(location, PaneView.GetFileDropTarget(new PaneRow(file.Name, "", file), location));
        Assert.AreEqual(location,
            PaneView.GetFileDropTarget(new PaneRow(folder.Name, "", folder, Related: true), location));
        Assert.IsNull(PaneView.GetFileDropTarget(new PaneRow(folder.Name, "", folder with { Missing = true }),
            location));
    }

    /// <summary>
    /// A canceled gesture or stale row index must not produce a selection range.
    /// </summary>
    [TestMethod]
    [DataRow(-1, 2, 5)]
    [DataRow(2, -1, 5)]
    [DataRow(5, 2, 5)]
    [DataRow(2, 5, 5)]
    [DataRow(0, 0, 0)]
    public void RightDragRejectsEndpointsOutsideCurrentList(int anchor, int end, int rowCount)
    {
        Assert.IsNull(PaneView.GetRightDragRange(anchor, end, rowCount));
    }

    /// <summary>
    /// The valid range includes both endpoints regardless of drag direction.
    /// </summary>
    [TestMethod]
    [DataRow(0, 4, 0, 4)]
    [DataRow(4, 0, 0, 4)]
    [DataRow(2, 2, 2, 2)]
    public void RightDragReturnsInclusiveRange(int anchor, int end, int first, int last)
    {
        Assert.AreEqual((first, last), PaneView.GetRightDragRange(anchor, end, rowCount: 5));
    }

    /// <summary>
    /// Background context menu opens only when a non-drag right click begins and ends below the items.
    /// </summary>
    [TestMethod]
    [DataRow(true, false, true, 100, 200, 102, 202, true)]
    [DataRow(false, false, true, 100, 200, 100, 200, false)]
    [DataRow(true, true, true, 100, 200, 100, 200, false)]
    [DataRow(true, false, false, 100, 200, 100, 200, false)]
    [DataRow(true, false, true, 100, 200, 108, 200, false)]
    [DataRow(true, false, true, 100, 200, 100, 208, false)]
    public void BackgroundMenuRequiresStationaryRightClickBelowItems(
        bool startedOnBackground, bool dragging, bool releasedOnBackground,
        double originX, double originY, double releaseX, double releaseY, bool expected)
    {
        // Act
        bool open = PaneView.ShouldOpenBackgroundMenu(startedOnBackground, dragging, releasedOnBackground,
            new System.Windows.Point(originX, originY), new System.Windows.Point(releaseX, releaseY),
            minHorizontalDrag: 4, minVerticalDrag: 4);

        // Assert
        Assert.AreEqual(expected, open);
    }
}
