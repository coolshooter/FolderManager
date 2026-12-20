using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.Domain.Tests;

/// <summary>
/// Verifies Usage scoring without a database or UI.
/// </summary>
[TestClass]
public sealed class UsageScoringTests
{
    /// <summary>
    /// Decay interpolates between its anchors and reaches zero at the retention cutoff.
    /// </summary>
    [TestMethod]
    [DataRow(1, 1d)]
    [DataRow(183, 0.55)]
    [DataRow(365, 0.1)]
    [DataRow(730, 0.05)]
    [DataRow(1095, 0d)]
    [DataRow(2000, 0d)]
    public void DecayMatchesRequiredPoints(int age, double expected) =>
        Assert.AreEqual(expected, UsageScoring.Decay(age), 0.0001);

    /// <summary>
    /// Native and virtual descendants contribute their time-weighted activity to ancestors.
    /// </summary>
    [TestMethod]
    public void CalculatesItemAndAncestorScores()
    {
        // Arrange
        const int today = 2000;
        string folder = Path.GetFullPath("logs");
        string file = Path.Combine(folder, "today.log");
        DailyUsage[] totals =
        [
            new("file", file, folder, today - 365, 20),
            new("folder", folder, Path.GetDirectoryName(folder), today, 1),
            new("category", null, folder, today, 3),
            new("nested", null, "category:category", today - 730, 20),
            new("shortcut", null, "home:", today, 1)
        ];
        var categoryIdToParentId = new Dictionary<string, string?>
        {
            ["category:category"] = folder,
            ["category:nested"] = "category:category"
        };
        var shortcut = new UsageCandidate("shortcut", file, "file");
        UsageCandidate[] candidates =
        [
            new("folder", folder, null), new("file", file, null),
            new("category", null, null), new("nested", null, null), shortcut
        ];

        // Act
        var itemIdToUsageScore = UsageScoring.Calculate(totals, categoryIdToParentId, candidates, today);

        // Assert
        Assert.AreEqual(7d, itemIdToUsageScore["folder"], 0.0001);
        Assert.AreEqual(2d, itemIdToUsageScore["file"], 0.0001);
        Assert.AreEqual(4d, itemIdToUsageScore["category"], 0.0001);
        Assert.AreEqual(1d, itemIdToUsageScore["nested"], 0.0001);
        Assert.AreEqual(3d,
            UsageScoring.GetItemScore(shortcut, itemIdToUsageScore, targetOnly: false), 0.0001);
        Assert.AreEqual(2d,
            UsageScoring.GetItemScore(shortcut, itemIdToUsageScore, targetOnly: true), 0.0001);
    }

    /// <summary>
    /// Category skipping requires both enough total usage and the configured branch share.
    /// </summary>
    [TestMethod]
    [DataRow(8d, 10d, 80, true)]
    [DataRow(7.9d, 10d, 80, false)]
    [DataRow(3d, 4d, 80, false)]
    public void CanSkipCategoryLevelUsesBranchShareAndMinimumUsage(double branchUsage,
        double categoryUsageTotal, int requiredSharePercent, bool expected)
    {
        Assert.AreEqual(expected, UsageScoring.CanSkipCategoryLevel(branchUsage, categoryUsageTotal,
            requiredSharePercent));
    }

    /// <summary>
    /// Category skipping rejects usage values that violate its input contract.
    /// </summary>
    [TestMethod]
    public void CanSkipCategoryLevelRejectsInvalidArguments()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            UsageScoring.CanSkipCategoryLevel(-1, 10, 85));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            UsageScoring.CanSkipCategoryLevel(11, 10, 85));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            UsageScoring.CanSkipCategoryLevel(5, double.NaN, 85));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            UsageScoring.CanSkipCategoryLevel(5, 10, 50));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            UsageScoring.CanSkipCategoryLevel(5, 10, 101));
    }
}
