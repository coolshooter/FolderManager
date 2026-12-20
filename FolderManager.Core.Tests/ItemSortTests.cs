using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.Core.Tests;

/// <summary>
/// Verifies column sorting without changing item group order.
/// </summary>
[TestClass]
public sealed class ItemSortTests
{
    /// <summary>
    /// Locations show all ordinary items even when the automatic-link limit is zero.
    /// </summary>
    [TestMethod]
    public void BuildShowsAllOrdinaryItems()
    {
        // Arrange
        var items = Enumerable.Range(1, 24)
            .Select(number => new WorkspaceItem($"item-{number}", $"Item {number}", ItemKind.Category, null))
            .ToArray();
        var settings = new AppSettings { OtherAutomaticLinkLimit = 0 };

        // Act
        var list = ItemList.Build(items, SortMode.Name, "", settings);

        // Assert
        Assert.AreEqual(items.Length, list.Items.Count);
    }

    /// <summary>
    /// Name sorting keeps non-English letters lower in both directions within each item type.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void SortByNameKeepsNonEnglishLettersLower(bool reversed)
    {
        // Arrange
        ItemKind[] kinds =
        [
            ItemKind.CategoryLink, ItemKind.Category, ItemKind.FolderLink,
            ItemKind.Folder, ItemKind.FileLink, ItemKind.File
        ];
        string[] englishNames = ["Zebra", "alpha", "2026 – 🗂️"];
        string[] otherNames = ["Éclair", "Cafe\u0301", "Alpha отчёт", "東京", "\U00010400"];
        var items = kinds.Reverse().SelectMany(kind => otherNames.Concat(englishNames)
            .Select(name => new WorkspaceItem($"{kind}-{name}", name, kind, null)));
        var comparer = StringComparer.CurrentCultureIgnoreCase;
        var expectedNames = OrderNames(englishNames).Concat(OrderNames(otherNames));

        // Act
        var ordered = ItemList.OrderItems(items, new ItemSort(SortMode.Name, reversed)).ToArray();

        // Assert
        CollectionAssert.AreEqual(kinds.SelectMany(kind => expectedNames.Select(name => $"{kind}-{name}"))
            .ToArray(), ordered.Select(item => item.Id).ToArray());

        IEnumerable<string> OrderNames(string[] names) => reversed
            ? names.OrderDescending(comparer)
            : names.Order(comparer);
    }

    /// <summary>
    /// Equal usage scores follow ascending Name order even when Usage is reversed.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void SortByUsageBreaksTiesByAscendingName(bool reversed)
    {
        // Arrange
        WorkspaceItem[] items =
        [
            new("mixed", "Alpha отчёт", ItemKind.Folder, null, Usage: 0),
            new("zebra", "Zebra", ItemKind.Folder, null, Usage: 0),
            new("beta", "Beta", ItemKind.Folder, null, Usage: 0),
            new("frequent", "Éclair", ItemKind.Folder, null, Usage: 5)
        ];
        string[] expected = reversed ? ["beta", "zebra", "mixed", "frequent"]
            : ["frequent", "beta", "zebra", "mixed"];

        // Act
        var list = ItemList.Build(items, new ItemSort(SortMode.Usage, reversed), "", new AppSettings());

        // Assert
        CollectionAssert.AreEqual(expected, list.Items.Select(item => item.Id).ToArray());
    }

    /// <summary>
    /// When equally used automatic shortcuts compete for the last spot, ascending Name order decides.
    /// </summary>
    [TestMethod]
    public void BuildBreaksAutomaticShortcutCutoffTiesByAscendingName()
    {
        // Arrange
        WorkspaceItem[] items =
        [
            new("mixed", "Alpha отчёт", ItemKind.FolderLink, null, Automatic: true, Usage: 5),
            new("zebra", "Zebra", ItemKind.FolderLink, null, Automatic: true, Usage: 5)
        ];
        var settings = new AppSettings { HomeAutomaticLinkLimit = 1 };

        // Act
        var list = ItemList.Build(items, SortMode.Usage, "", settings, home: true);

        // Assert
        CollectionAssert.AreEqual(new[] { "zebra" }, list.Items.Select(item => item.Id).ToArray());
    }

    /// <summary>
    /// Each column reverses within item groups, using its own default when selected.
    /// </summary>
    [TestMethod]
    [DataRow(SortMode.Name, true, false)]
    [DataRow(SortMode.Usage, false, false)]
    [DataRow(SortMode.Modified, false, false)]
    [DataRow(SortMode.Name, true, true)]
    [DataRow(SortMode.Usage, false, true)]
    [DataRow(SortMode.Modified, false, true)]
    public void SelectingColumnAndReversingKeepsGroupsInPlace(SortMode column, bool alphaFirst, bool home)
    {
        // Arrange
        var date = new DateTime(2026, 1, 1);
        ItemKind[] groupOrder =
        [
            ItemKind.CategoryLink, ItemKind.Category, ItemKind.FolderLink,
            ItemKind.Folder, ItemKind.FileLink, ItemKind.File
        ];
        var items = groupOrder.Reverse().SelectMany((kind, index) => new WorkspaceItem[]
        {
            new($"{kind}-beta", "Beta", kind, null, TargetId: $"{kind}-target-beta",
                Automatic: home && kind is ItemKind.FolderLink or ItemKind.FileLink,
                Modified: date.AddDays(2 * index + 1), Usage: 2 * index + 2),
            new($"{kind}-alpha", "Alpha", kind, null, TargetId: $"{kind}-target-alpha",
                Modified: date.AddDays(2 * index), Usage: 2 * index + 1)
        }).ToArray();
        var settings = new AppSettings();
        var previous = new ItemSort(column == SortMode.Usage ? SortMode.Name : SortMode.Usage, Reversed: true);

        // Act
        var chosen = previous.Select(column);
        var forward = ItemList.Build(items, chosen, "", settings, home);
        var reverse = ItemList.Build(items, chosen.Select(column), "", settings, home);

        // Assert
        string first = alphaFirst ? "alpha" : "beta";
        string second = alphaFirst ? "beta" : "alpha";
        CollectionAssert.AreEqual(groupOrder.SelectMany(kind => new[] { $"{kind}-{first}", $"{kind}-{second}" })
            .ToArray(), forward.Items.Select(item => item.Id).ToArray());
        CollectionAssert.AreEqual(groupOrder.SelectMany(kind => new[] { $"{kind}-{second}", $"{kind}-{first}" })
            .ToArray(), reverse.Items.Select(item => item.Id).ToArray());
    }
}
