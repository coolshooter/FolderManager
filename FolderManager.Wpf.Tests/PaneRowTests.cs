using FolderManager.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.Wpf.Tests;

/// <summary>
/// Tests the display model used by the WPF item templates.
/// </summary>
[TestClass]
public sealed class PaneRowTests
{
    /// <summary>
    /// Preserves item order and marks visible boundaries, except when folders lead directly into files.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ItemRowsMarkVisibleGroupBoundaries(bool showFileLink)
    {
        // Arrange
        List<WorkspaceItem> items =
        [
            new("link", "Category shortcut", ItemKind.CategoryLink, null),
            new("category", "Category", ItemKind.Category, null),
            new(null, "Folder A", ItemKind.Folder, @"C:\Folder A"),
            new(null, "Folder B", ItemKind.Folder, @"C:\Folder B")
        ];

        if (showFileLink)
        {
            items.Add(new("file-link", "Notes shortcut", ItemKind.FileLink, @"C:\Notes.txt"));
        }

        items.Add(new(null, "Notes", ItemKind.File, @"C:\Notes.txt"));

        // Act
        var rows = PaneRow.CreateItemRows(items, peakUsage: 0).ToArray();

        // Assert
        CollectionAssert.AreEqual(items, rows.Select(row => row.Item).ToArray());
        bool[] expectedDividers = showFileLink ? [true, true, false, true, true, false]
            : [true, true, false, false, false];
        CollectionAssert.AreEqual(expectedDividers, rows.Select(row => row.EndsItemGroup).ToArray());
    }

    /// <summary>
    /// The usage marker grows from zero to four bars relative to the location's highest score.
    /// </summary>
    [TestMethod]
    [DataRow(0d, 0)]
    [DataRow(1d, 1)]
    [DataRow(4d, 2)]
    [DataRow(6d, 3)]
    [DataRow(8d, 4)]
    public void UsageMarkerGrowsWithRelativeScore(double usage, int bars)
    {
        // Arrange
        var item = new WorkspaceItem(null, "notes.txt", ItemKind.File, "notes.txt", Usage: usage);

        // Act
        var row = PaneRow.For(item, peakUsage: 8);

        // Assert
        Assert.AreEqual(usage > 0, row.ShowsUsage);
        Assert.AreEqual(bars, row.UsageBars);
    }

    /// <summary>
    /// Aliased and double-pinned links expose the correct text, icon, and flags.
    /// </summary>
    [TestMethod]
    public void LinkRowShowsTargetAndPinState()
    {
        // Arrange
        var item = new WorkspaceItem("link", "Reports", ItemKind.CategoryLink, null, "target", "Quarterly", 2);

        // Act
        var row = PaneRow.For(item);

        // Assert
        Assert.AreEqual("Reports", row.Name);
        Assert.AreEqual(" (Quarterly)", row.Alias);
        Assert.AreEqual("CategoryLink", row.Symbol);
        Assert.IsTrue(row.DoublePinned);
        Assert.IsFalse(row.Missing);
    }

    /// <summary>
    /// Hidden items are marked for dimming without marking navigation rows.
    /// </summary>
    [TestMethod]
    public void OnlyHiddenItemsExposeTheHiddenFlag()
    {
        // Arrange
        var file = new WorkspaceItem(null, "notes.txt", ItemKind.File, "notes.txt");

        // Act
        var hiddenRow = PaneRow.For(file with { IsHidden = true });
        var visibleRow = PaneRow.For(file);
        var navigationRow = new PaneRow("Go up", "Up", Action: "Up");

        // Assert
        Assert.IsTrue(hiddenRow.IsHidden);
        Assert.IsFalse(visibleRow.IsHidden);
        Assert.IsFalse(navigationRow.IsHidden);
        Assert.AreEqual("File", visibleRow.Type);
        Assert.IsNull(navigationRow.Type);
    }

    /// <summary>
    /// Each item kind resolves to the expected vector palette colors.
    /// </summary>
    [TestMethod]
    [DataRow(ItemKind.Folder, ItemKind.FolderLink, "#F5D899", "#A87D41")]
    [DataRow(ItemKind.Category, ItemKind.CategoryLink, "#E5CBFB", "#8A71A7")]
    [DataRow(ItemKind.File, ItemKind.FileLink, "#ECF2FB", "#606979")]
    public void ItemColorsMatchConfiguredIconPalette(ItemKind kind, ItemKind link, string fill, string stroke)
    {
        // Arrange
        Glyph.SetPalette(new AppSettings());

        // Act
        var colors = Glyph.ItemColors(kind);

        // Assert
        Assert.AreEqual((fill, stroke), colors);
        Assert.AreEqual(colors, Glyph.ItemColors(link));
    }

    /// <summary>
    /// Hidden folders and links to hidden folders show the eye-off folder marker.
    /// </summary>
    [TestMethod]
    [DataRow(ItemKind.Folder, true, true)]
    [DataRow(ItemKind.FolderLink, true, true)]
    [DataRow(ItemKind.Folder, false, false)]
    [DataRow(ItemKind.File, true, false)]
    [DataRow(ItemKind.Category, true, false)]
    public void HiddenFolderMarkerAppliesOnlyToHiddenFoldersAndFolderLinks(
        ItemKind kind, bool isHidden, bool expected)
    {
        // Arrange
        var item = new WorkspaceItem(null, ".git", kind, ".git") { IsHidden = isHidden };

        // Act
        bool showsMarker = Glyph.ShowsHiddenFolderMarker(kind, item);

        // Assert
        Assert.AreEqual(expected, showsMarker);
    }

    /// <summary>
    /// Item icons resolve from an explicit symbol or fall back to the bound item's kind.
    /// </summary>
    [TestMethod]
    public void GlyphResolvesItemKindFromSymbolOrBoundItem()
    {
        // Arrange
        var folder = new WorkspaceItem("id", "Reports", ItemKind.Folder, @"C:\Reports", Missing: true);
        var file = new WorkspaceItem("id2", "notes.txt", ItemKind.File, @"C:\Reports\notes.txt", Missing: true);

        // Act
        var fromFolderItem = Glyph.ResolveItemKind("", folder);
        var fromFileItem = Glyph.ResolveItemKind(null, file);
        var fromExplicitSymbol = Glyph.ResolveItemKind(nameof(ItemKind.FolderLink), folder);
        var fromNonItemSymbol = Glyph.ResolveItemKind("Info", folder);

        // Assert
        Assert.AreEqual(ItemKind.Folder, fromFolderItem);
        Assert.AreEqual(ItemKind.File, fromFileItem);
        Assert.AreEqual(ItemKind.FolderLink, fromExplicitSymbol);
        Assert.IsNull(fromNonItemSymbol);
    }

    /// <summary>
    /// Relative link paths replace the main name only when enabled, outside categories, and without a
    /// custom link label.
    /// </summary>
    [TestMethod]
    public void ItemRowsPopulateRelativeLinkPathOnlyOutsideCategoriesWhenEnabled()
    {
        // Arrange
        var folderLocation = new Location(@"C:\Projects");
        var categoryLocation = new Location(null, "cat-1");
        WorkspaceItem[] items =
        [
            new("l1", "notes.txt", ItemKind.FileLink, @"C:\Projects\Alpha\Beta\notes.txt", TargetId: "t1",
                TargetName: "notes.txt"),
            new("l2", "My Notes", ItemKind.FileLink, @"C:\Projects\Alpha\Beta\notes.txt", TargetId: "t1",
                TargetName: "notes.txt"),
            new(null, "readme.md", ItemKind.File, @"C:\Projects\readme.md")
        ];

        // Act
        var enabledInFolder = PaneRow.CreateItemRows(items, 0, folderLocation, showRelativeLinkPaths: true)
            .ToArray();
        var disabledInFolder = PaneRow.CreateItemRows(items, 0, folderLocation, showRelativeLinkPaths: false)
            .ToArray();
        var enabledInCategory = PaneRow.CreateItemRows(items, 0, categoryLocation, showRelativeLinkPaths: true)
            .ToArray();

        // Assert
        Assert.IsTrue(enabledInFolder[0].ShowsRelativePath);
        Assert.AreEqual(@"Alpha\Beta\notes.txt", enabledInFolder[0].RelativePath);
        Assert.AreEqual(@"Alpha\Beta\notes.txt", enabledInFolder[0].DisplayName);
        Assert.IsFalse(enabledInFolder[1].ShowsRelativePath);
        Assert.AreEqual("My Notes", enabledInFolder[1].DisplayName);
        Assert.AreEqual(" (notes.txt)", enabledInFolder[1].Alias);
        Assert.IsFalse(enabledInFolder[2].ShowsRelativePath);
        Assert.IsFalse(disabledInFolder[0].ShowsRelativePath);
        Assert.IsFalse(enabledInCategory[0].ShowsRelativePath);
    }

    /// <summary>
    /// Start-trimmed text keeps the trailing portion and prefixes three dots when space is insufficient.
    /// </summary>
    [TestMethod]
    [DataRow(@"Alpha\Beta\Gamma", 20, @"Alpha\Beta\Gamma")]
    [DataRow(@"Alpha\Beta\Gamma", 10, @"...a\Gamma")]
    [DataRow(@"Alpha\Beta\Gamma", 3, "...")]
    [DataRow(@"Alpha\Beta\Gamma", 2, "")]
    [DataRow(@"Alpha\Beta\Gamma", 0, "")]
    [DataRow("", 10, "")]
    public void StartTrimmedTextKeepsTrailingPartWithLeadingEllipsis(string text, double width, string expected)
    {
        // Arrange
        static double MeasureMonospace(string value) => value.Length;

        // Act
        string trimmed = StartTrimmedText.TruncateFromStart(text, width, MeasureMonospace);

        // Assert
        Assert.AreEqual(expected, trimmed);
    }

    /// <summary>
    /// Start-trimmed text validates required arguments and rejects NaN widths.
    /// </summary>
    [TestMethod]
    public void StartTrimmedTextHandlesInvalidInputs()
    {
        // Act & Assert
        Assert.ThrowsExactly<ArgumentNullException>(() =>
            StartTrimmedText.TruncateFromStart(null!, 10, value => value.Length));
        Assert.ThrowsExactly<ArgumentNullException>(() =>
            StartTrimmedText.TruncateFromStart("abc", 10, null!));
        Assert.AreEqual("", StartTrimmedText.TruncateFromStart("abc", double.NaN, value => value.Length));
    }
}
