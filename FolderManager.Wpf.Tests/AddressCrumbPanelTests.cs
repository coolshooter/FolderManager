using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.Wpf.Tests;

/// <summary>
/// Checks breadcrumb fitting without creating an application window.
/// </summary>
[TestClass]
public sealed class AddressCrumbPanelTests
{
    /// <summary>
    /// Short breadcrumbs can all fit even when the trail has more than three.
    /// </summary>
    [TestMethod]
    public void FitTrailShowsAllShortCrumbsAtTheirNaturalWidth()
    {
        Assert.AreEqual((0, 120d), AddressCrumbPanel.FitTrail([24, 24, 24, 24, 24], 120));
    }

    /// <summary>
    /// Only the longest contiguous suffix of whole breadcrumbs is shown.
    /// </summary>
    [TestMethod]
    public void FitTrailKeepsFullWidthsAndHidesEarlierAncestors()
    {
        double[] widths = [60, 24, 120, 24, 100];

        Assert.AreEqual((2, 244d), AddressCrumbPanel.FitTrail(widths, 244));
        Assert.AreEqual((3, 124d), AddressCrumbPanel.FitTrail(widths, 243));
    }

    /// <summary>
    /// An empty trail stays empty, and an oversized destination keeps its natural width for clipping.
    /// </summary>
    [TestMethod]
    public void FitTrailHandlesEmptyAndVeryNarrowBars()
    {
        Assert.AreEqual((0, 0d), AddressCrumbPanel.FitTrail([], 120));
        Assert.AreEqual((1, 100d), AddressCrumbPanel.FitTrail([24, 100], 14));
    }

    /// <summary>
    /// Hiding ancestors leaves no leading gap, and the full trail stays left-aligned on resize.
    /// </summary>
    [STATestMethod]
    public void ArrangeStartsAtLeftWithOrWithoutHiddenAncestors()
    {
        var panel = new AddressCrumbPanel();
        for (int index = 0; index < 4; index++)
        {
            panel.Breadcrumbs.Add(new Border { Width = 36, Height = 24 });
        }

        LayOut(panel, 110);

        Assert.AreEqual(Visibility.Hidden, panel.Breadcrumbs[1].Visibility);
        Assert.AreEqual(0d, LayoutInformation.GetLayoutSlot((Border)panel.Breadcrumbs[2]).Left);
        Assert.AreEqual(72d, LayoutInformation.GetLayoutSlot((Border)panel.Breadcrumbs[3]).Right);

        LayOut(panel, 160);

        Assert.AreEqual(Visibility.Visible, panel.Breadcrumbs[0].Visibility);
        Assert.AreEqual(0d, LayoutInformation.GetLayoutSlot((Border)panel.Breadcrumbs[0]).Left);
        Assert.AreEqual(144d, LayoutInformation.GetLayoutSlot((Border)panel.Breadcrumbs[3]).Right);
        Assert.AreEqual(Visibility.Collapsed, panel.Children[0].Visibility);
        Assert.AreEqual(Visibility.Collapsed, panel.Children[2].Visibility);
    }

    /// <summary>
    /// When the last label alone is too wide, its end is still positioned inside the bar.
    /// </summary>
    [STATestMethod]
    public void ArrangeKeepsTheEndOfAnOversizedDestinationVisible()
    {
        var destination = new Border { Width = 140, Height = 24 };
        var panel = new AddressCrumbPanel();
        panel.Breadcrumbs.Add(destination);

        LayOut(panel, 100);

        Assert.AreEqual(100d, panel.DesiredSize.Width);
        Assert.AreEqual(new Rect(-72, 0, 140, 24), LayoutInformation.GetLayoutSlot(destination));

        panel.Children[0].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        LayOut(panel, 100);

        Assert.AreEqual(-4d, LayoutInformation.GetLayoutSlot(destination).Left);

        panel.Children[2].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        LayOut(panel, 100);

        Assert.AreEqual(-72d, LayoutInformation.GetLayoutSlot(destination).Left);
    }

    /// <summary>
    /// The first left-chevron activation reveals the hidden parent of an oversized destination.
    /// </summary>
    [STATestMethod]
    public void BrowseEarlierRevealsParentWithoutPanningTheDestinationFirst()
    {
        // Arrange
        var parent = new Border { Width = 35, Height = 24 };
        var destination = new Border { Width = 140, Height = 24 };
        var panel = new AddressCrumbPanel();
        panel.Breadcrumbs.Add(parent);
        panel.Breadcrumbs.Add(destination);
        LayOut(panel, 100);
        Assert.AreEqual(Visibility.Hidden, parent.Visibility);

        // Act
        panel.Children[0].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        LayOut(panel, 100);

        // Assert
        Assert.AreEqual(Visibility.Visible, parent.Visibility);
        Assert.AreEqual(Visibility.Hidden, destination.Visibility);
        Assert.AreEqual(0d, LayoutInformation.GetLayoutSlot(parent).Left);
    }

    /// <summary>
    /// The chevrons reveal adjacent path items and stop at either end of the trail.
    /// </summary>
    [STATestMethod]
    public void BrowseMovesBetweenEarlierItemsAndTheDestination()
    {
        var panel = new AddressCrumbPanel();
        foreach (double width in new double[] { 64, 36, 36 })
        {
            panel.Breadcrumbs.Add(new Border { Width = width, Height = 24 });
        }

        LayOut(panel, 110);
        var earlier = panel.Children[0];
        var later = panel.Children[2];
        Assert.IsTrue(earlier.IsEnabled);
        Assert.IsTrue(later.IsEnabled);

        earlier.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        LayOut(panel, 110);

        Assert.AreEqual(Visibility.Visible, panel.Breadcrumbs[0].Visibility);
        Assert.AreEqual(Visibility.Hidden, panel.Breadcrumbs[2].Visibility);

        earlier.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        LayOut(panel, 110);

        Assert.AreEqual(Visibility.Visible, panel.Breadcrumbs[0].Visibility);
        Assert.AreEqual(Visibility.Hidden, panel.Breadcrumbs[2].Visibility);

        later.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        LayOut(panel, 110);

        Assert.AreEqual(Visibility.Hidden, panel.Breadcrumbs[0].Visibility);
        Assert.AreEqual(Visibility.Visible, panel.Breadcrumbs[2].Visibility);

        later.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        LayOut(panel, 110);

        Assert.AreEqual(Visibility.Hidden, panel.Breadcrumbs[0].Visibility);
        Assert.AreEqual(Visibility.Visible, panel.Breadcrumbs[2].Visibility);
    }

    private static void LayOut(AddressCrumbPanel panel, double width)
    {
        panel.Measure(new Size(width, 24));
        panel.Arrange(new Rect(0, 0, width, 24));
    }
}
