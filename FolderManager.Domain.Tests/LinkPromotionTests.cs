using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.Domain.Tests;

/// <summary>
/// Verifies shortcut target selection using an in-memory hierarchy.
/// </summary>
[TestClass]
public sealed class LinkPromotionTests
{
    /// <summary>
    /// Each branch in a three-item location follows its own stopping rule.
    /// </summary>
    [TestMethod]
    public void SelectTargetsEvaluatesEachFrequentBranchIndependently()
    {
        // Arrange
        var folderToChildren = new Dictionary<string, (string Path, double Usage)[]>
        {
            ["B"] = [("One", 8), ("Two", 6), ("Direct", 3), ("Borderline", 2)],
            ["One"] = [("Leaf", 8), ("Unused", 0)],
            ["Two"] = [("Left", 3), ("Right", 3)]
        };

        // Act
        var targets = new LinkPromotion(25, 3)
            .SelectTargets("B", folder => folderToChildren.GetValueOrDefault(folder) ?? []).ToArray();

        // Assert
        CollectionAssert.AreEquivalent(new[] { "Leaf", "Two", "Direct" }, targets);
    }

    /// <summary>
    /// An unused tree creates no shortcuts, even at the lowest cutoff.
    /// </summary>
    [TestMethod]
    public void SelectTargetsIgnoresZeroUsage()
    {
        var targets = new LinkPromotion(0, 3).SelectTargets("B", _ => [("Unused", 0)]);

        Assert.IsEmpty(targets.ToArray());
    }

    /// <summary>
    /// Exact cutoff values stay excluded at percentages that are inexact in binary floating point.
    /// </summary>
    [TestMethod]
    public void SelectTargetsExcludesAnExactCustomCutoff()
    {
        var targets = new LinkPromotion(58, 3).SelectTargets("B", folder => folder == "B"
            ? [("Top", 100), ("Borderline", 58), ("Above", 59)] : []);

        CollectionAssert.AreEquivalent(new[] { "Top", "Above" }, targets.ToArray());
    }

    /// <summary>
    /// Both selection settings enforce their supported ranges.
    /// </summary>
    [TestMethod]
    [DataRow(-1, 3)]
    [DataRow(101, 3)]
    [DataRow(25, 0)]
    [DataRow(25, 1001)]
    public void ConstructorRejectsOutOfRangeSettings(int cutoff, int limit) =>
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new LinkPromotion(cutoff, limit));

    /// <summary>
    /// Invalid scores cannot affect a branch's relative cutoff.
    /// </summary>
    [TestMethod]
    [DataRow(-1d)]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    public void SelectTargetsRejectsInvalidUsage(double usage) =>
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new LinkPromotion(25, 3).SelectTargets("B", _ => [("Child", usage)]).ToArray());
}
