namespace FolderManager.Domain;

/// <summary>
/// Selects the targets that represent a nested folder in an ancestor's automatic links.
/// </summary>
public sealed class LinkPromotion
{
    private readonly int relativeUsagePercent;
    private readonly int directLinkLimit;

    /// <summary>
    /// Sets the cutoff (0–100 percent of the top score, exclusive for other items) and the maximum
    /// number of frequent items to promote separately (1–1000).
    /// </summary>
    public LinkPromotion(int relativeUsagePercent, int directLinkLimit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(relativeUsagePercent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(relativeUsagePercent, 100);
        ArgumentOutOfRangeException.ThrowIfLessThan(directLinkLimit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(directLinkLimit, 1000);
        this.relativeUsagePercent = relativeUsagePercent;
        this.directLinkLimit = directLinkLimit;
    }

    /// <summary>
    /// Returns target paths for a direct subfolder of the receiving pane. The subfolder itself is
    /// already visible there, so a crowded subfolder needs no additional link in that pane.
    /// </summary>
    /// <param name="folder">The native path of the subfolder being represented.</param>
    /// <param name="getChildren">Gets direct native children and their finite, non-negative Usage scores.
    /// Files and empty folders both return no children.</param>
    public IEnumerable<string> SelectTargets(string folder,
        Func<string, IReadOnlyList<(string Path, double Usage)>> getChildren)
    {
        ArgumentNullException.ThrowIfNull(getChildren);
        var frequent = SelectFrequent(folder, getChildren);
        if (frequent.Count > directLinkLimit)
        {
            yield break;
        }

        foreach (string child in frequent)
        {
            string target = child;
            while (SelectFrequent(target, getChildren) is [var soleChild])
            {
                target = soleChild;
            }

            yield return target;
        }
    }

    private List<string> SelectFrequent(string folder,
        Func<string, IReadOnlyList<(string Path, double Usage)>> getChildren)
    {
        var children = getChildren(folder);
        if (children.Count == 0)
        {
            return [];
        }

        double topUsage = 0;
        foreach (var (_, usage) in children)
        {
            if (!double.IsFinite(usage) || usage < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(getChildren),
                    "Child Usage must be finite and non-negative.");
            }

            topUsage = Math.Max(topUsage, usage);
        }

        return children.Where(item => item.Usage > 0 &&
                (item.Usage == topUsage || relativeUsagePercent == 0 ||
                    item.Usage / topUsage > relativeUsagePercent / 100d))
            .Select(item => item.Path).ToList();
    }
}
