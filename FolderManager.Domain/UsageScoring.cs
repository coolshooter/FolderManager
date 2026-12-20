namespace FolderManager.Domain;

/// <summary>
/// Calculates item scores from daily interaction totals and the workspace hierarchy.
/// </summary>
public static class UsageScoring
{
    private const int FirstYearDays = 365;
    private const int SecondYearDays = 730;

    /// <summary>
    /// Specifies how many days of usage history remain relevant to scoring.
    /// </summary>
    public const int RetentionDays = 1095;

    /// <summary>
    /// Returns the piecewise-linear weight for the age of a daily total.
    /// </summary>
    public static double Decay(double days) => days switch
    {
        <= 1 => 1,
        <= FirstYearDays => 1 - 0.9 * (days - 1) / (FirstYearDays - 1),
        <= SecondYearDays => 0.1 - 0.05 * (days - FirstYearDays) / (SecondYearDays - FirstYearDays),
        _ => Math.Max(0, 0.05 * (RetentionDays - days) / (RetentionDays - SecondYearDays))
    };

    /// <summary>
    /// Combines each item's own activity with activity in its descendants.
    /// </summary>
    public static IReadOnlyDictionary<string, double> Calculate(IEnumerable<DailyUsage> totals,
        IReadOnlyDictionary<string, string?> categoryIdToParentId,
        IReadOnlyList<UsageCandidate> candidates,
        int today)
    {
        var itemIdToUsageScore = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var keys = candidates.SelectMany(item => new[] { item.Key, item.Path, item.TargetId })
            .OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var parentIdToUsageWeight = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        foreach (var total in totals)
        {
            double weight = total.Weight * Decay(today - total.Day);
            Add(total.ItemId, weight);
            if (total.Path is { } path)
            {
                AddNativeAncestors(path, weight);
            }
            else if (total.Parent is { } parent)
            {
                parentIdToUsageWeight[parent] = parentIdToUsageWeight.GetValueOrDefault(parent) + weight;
            }
        }

        foreach (var (origin, weight) in parentIdToUsageWeight)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (string? parent = origin; parent is not null && seen.Add(parent);
                 parent = categoryIdToParentId.GetValueOrDefault(parent))
            {
                if (parent.StartsWith(WorkspaceAddress.CategoryPrefix, StringComparison.Ordinal))
                {
                    Add(parent[WorkspaceAddress.CategoryPrefix.Length..], weight);
                }
                else if (!parent.Equals(WorkspaceAddress.Home, StringComparison.OrdinalIgnoreCase))
                {
                    AddNativeAncestors(parent, weight);
                }
            }
        }

        foreach (var item in candidates)
        {
            if (item.TargetId is null && item.Path is { } path)
            {
                itemIdToUsageScore[item.Key] = itemIdToUsageScore.GetValueOrDefault(path);
            }
        }

        return itemIdToUsageScore;

        void AddNativeAncestors(string? path, double weight)
        {
            for (; path is not null; path = Path.GetDirectoryName(path))
            {
                Add(path, weight);
            }
        }

        void Add(string key, double weight)
        {
            if (keys.Contains(key))
            {
                itemIdToUsageScore[key] = itemIdToUsageScore.GetValueOrDefault(key) + weight;
            }
        }
    }

    /// <summary>
    /// Includes a shortcut's target score and optionally its own recorded activity.
    /// </summary>
    public static double GetItemScore(UsageCandidate item,
        IReadOnlyDictionary<string, double> itemIdToUsageScore, bool targetOnly) =>
        (targetOnly ? 0 : itemIdToUsageScore.GetValueOrDefault(item.Key)) +
        (item.TargetId is { } target ? itemIdToUsageScore.GetValueOrDefault(item.Path ?? target) : 0);

    /// <summary>
    /// Determines whether the most-used category branch qualifies to skip its current category level.
    /// </summary>
    /// <param name="branchUsage">The non-negative Usage score of the branch being considered.</param>
    /// <param name="categoryUsageTotal">
    /// The non-negative sum of Usage scores for all category branches at the current level.
    /// </param>
    /// <param name="requiredSharePercent">
    /// The required percentage share of <paramref name="categoryUsageTotal"/>; valid values are 51
    /// through 100.
    /// </param>
    /// <returns>
    /// <see langword="true"/> when the category has at least five Usage points and the branch
    /// reaches the required share; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool CanSkipCategoryLevel(double branchUsage, double categoryUsageTotal,
        int requiredSharePercent)
    {
        if (!double.IsFinite(branchUsage) || branchUsage < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(branchUsage),
                "Branch Usage must be a finite, non-negative value.");
        }

        if (!double.IsFinite(categoryUsageTotal) || categoryUsageTotal < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(categoryUsageTotal),
                "Category Usage total must be a finite, non-negative value.");
        }

        if (branchUsage > categoryUsageTotal)
        {
            throw new ArgumentOutOfRangeException(nameof(branchUsage),
                "Branch Usage cannot exceed the category Usage total.");
        }

        if (requiredSharePercent is < 51 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(requiredSharePercent),
                "Required share percentage must be between 51 and 100.");
        }

        return categoryUsageTotal >= 5 &&
            branchUsage / categoryUsageTotal * 100 >= requiredSharePercent;
    }
}
