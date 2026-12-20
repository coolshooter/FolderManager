using System.Windows;
using System.Windows.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.Wpf.Tests;

/// <summary>
/// Tests how the link path is drawn when WPF arranges it in less space than it was measured in.
/// </summary>
[TestClass]
public sealed class StartTrimmedTextTests
{
    /// <summary>
    /// Draws the ending with three leading dots in a narrow slot and restores the full path when widened.
    /// </summary>
    [STATestMethod]
    public void DrawsLeadingEllipsisWhenArrangeSlotIsNarrowerThanMeasure()
    {
        // Arrange
        const string path = @"Projects\Quarterly reports\summary.txt";
        var label = new StartTrimmedText { Text = path };
        label.Measure(new Size(double.PositiveInfinity, 24));

        // Act
        label.Arrange(new Rect(0, 0, 80, 24));
        string narrowText = GetDrawnText(VisualTreeHelper.GetDrawing(label));
        label.Arrange(new Rect(0, 0, 400, 24));
        string wideText = GetDrawnText(VisualTreeHelper.GetDrawing(label));

        // Assert
        Assert.StartsWith("...", narrowText);
        Assert.EndsWith("summary.txt", narrowText);
        Assert.AreEqual(path, wideText);
    }

    private static string GetDrawnText(Drawing? drawing) => drawing switch
    {
        GlyphRunDrawing glyphs => string.Concat(glyphs.GlyphRun.Characters),
        DrawingGroup group => string.Concat(group.Children.Select(GetDrawnText)),
        _ => ""
    };
}
