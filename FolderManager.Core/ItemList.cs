using System.Globalization;
using System.Text;

namespace FolderManager.Core;

/// <summary>
/// An ordered list of visible items in a location.
/// </summary>
public sealed record ItemList(IReadOnlyList<WorkspaceItem> Items, int Total)
{
    private static int GetGroupOrder(ItemKind kind) => kind switch
    {
        ItemKind.CategoryLink => 0,
        ItemKind.Category => 1,
        ItemKind.FolderLink => 2,
        ItemKind.Folder => 3,
        ItemKind.FileLink => 4,
        _ => 5
    };

    /// <summary>
    /// Sorts within each item type by the selected column, using ascending Name order for Usage ties.
    /// </summary>
    public static IOrderedEnumerable<WorkspaceItem> OrderItems(IEnumerable<WorkspaceItem> items, ItemSort sort)
    {
        var byGroup = items.OrderBy(item => GetGroupOrder(item.Kind));
        var textComparer = StringComparer.CurrentCultureIgnoreCase;
        return sort.Mode switch
        {
            SortMode.Modified => WithinGroup(item => item.Modified).ThenBy(item => item.Name, textComparer),
            SortMode.Usage => ThenByName(WithinGroup(item => item.Usage), descending: false),
            SortMode.Type => WithinGroup(item => item.TypeName, textComparer)
                .ThenBy(item => item.Name, textComparer),
            _ => ThenByName(byGroup, sort.Descending)
        };

        IOrderedEnumerable<WorkspaceItem> WithinGroup<TKey>(Func<WorkspaceItem, TKey> key,
            IComparer<TKey>? comparer = null) => sort.Descending
            ? byGroup.ThenByDescending(key, comparer)
            : byGroup.ThenBy(key, comparer);
    }

    private static IOrderedEnumerable<WorkspaceItem> ThenByName(
        IOrderedEnumerable<WorkspaceItem> ordered, bool descending)
    {
        var byAlphabet = ordered.ThenBy(item => HasNonEnglishLetters(item.Name));
        var textComparer = StringComparer.CurrentCultureIgnoreCase;
        return descending ? byAlphabet.ThenByDescending(item => item.Name, textComparer)
            : byAlphabet.ThenBy(item => item.Name, textComparer);
    }

    private static bool HasNonEnglishLetters(string name)
    {
        bool followsEnglishLetter = false;
        foreach (Rune character in name.EnumerateRunes())
        {
            if (character.IsAscii)
            {
                followsEnglishLetter = char.IsAsciiLetter((char)character.Value);
                continue;
            }

            // A decomposed accent on A–Z counts the same as a precomposed accented letter.
            if (Rune.IsLetter(character) || (followsEnglishLetter &&
                Rune.GetUnicodeCategory(character) is UnicodeCategory.NonSpacingMark or
                    UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark))
            {
                return true;
            }

            followsEnglishLetter = false;
        }

        return false;
    }

    /// <summary>
    /// Builds the list using the column's default direction.
    /// </summary>
    public static ItemList Build(IReadOnlyList<WorkspaceItem> items, SortMode sort, string query,
        AppSettings settings, bool home = false) =>
        Build(items, new ItemSort(sort), query, settings, home);

    /// <summary>
    /// Applies ordering, filtering, and the automatic shortcut cap. Home keeps its cap while filtering.
    /// </summary>
    public static ItemList Build(IReadOnlyList<WorkspaceItem> items, ItemSort sort, string query,
        AppSettings settings, bool home = false)
    {
        query = query.Trim();
        var available = items.Where(item => settings.CanShowItem(item, home)).ToList();
        int total = available.Count;
        if (home)
        {
            var manualTargets = items.Where(item => !item.Automatic && item.IsLink)
                .Select(item => item.TargetId).ToHashSet();
            available.RemoveAll(item => item.Automatic && item.Pin == 0 &&
                (item.Missing || item.Usage <= 0 || manualTargets.Contains(item.TargetId)));
        }

        if (home || query.Length == 0)
        {
            int automaticLimit = home ? settings.HomeAutomaticLinkLimit : settings.OtherAutomaticLinkLimit;
            int automaticAllowance = Math.Max(0, automaticLimit -
                available.Count(item => item.Automatic && item.Pin > 0));
            var automaticByUsage = available.Where(item => item.Automatic && item.Pin == 0)
                .OrderByDescending(item => item.Usage);
            var hiddenAuto = ThenByName(automaticByUsage, descending: false)
                .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
                .Skip(automaticAllowance)
                .Select(item => item.Key).ToHashSet();
            available.RemoveAll(item => hiddenAuto.Contains(item.Key));
        }

        var matching = available.Where(item => item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            item.TargetName?.Contains(query, StringComparison.OrdinalIgnoreCase) == true);
        return new(OrderItems(matching, sort).ToList(), home ? available.Count : total);
    }
}
