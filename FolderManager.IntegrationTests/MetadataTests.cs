using FolderManager.Core;
using FolderManager.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.IntegrationTests;

/// <summary>
/// Verifies behavior across independent workspace sessions.
/// </summary>
[TestClass]
public sealed class MetadataTests
{
    /// <summary>
    /// Daily maintenance retains missing records up to the configured capacity.
    /// </summary>
    [TestMethod]
    public void MaintenancePrunesMissingRecordsOncePerDay()
    {
        // Arrange
        using var test = new TestWorkspace();
        var workspace = test.Workspace;
        workspace.Settings.MissingLimit = 2;
        foreach (string name in new[] { "first.txt", "second.txt", "third.txt" })
        {
            var file = workspace.Create(test.Root, name, ItemKind.File);
            workspace.RecordUse(file);
            File.Delete(file.Path!);
        }

        // Act
        workspace.Maintain();
        workspace.Settings.MissingLimit = 1;
        workspace.Maintain();

        // Assert
        Assert.HasCount(2, workspace.MissingItems());
    }

    /// <summary>
    /// Independent sessions add usage without losing concurrent updates.
    /// </summary>
    [TestMethod]
    public async Task ConcurrentUsageIsAccumulated()
    {
        // Arrange
        using var test = new TestWorkspace();
        var a = test.Workspace;
        var b = new Workspace(new MetadataStore(test.Database), new AppSettings());
        var file = a.Create(test.Root, "log.txt", ItemKind.File);

        // Act
        await Task.WhenAll(Task.Run(() => Record(a)), Task.Run(() => Record(b)));

        // Assert
        Assert.AreEqual(12d, a.GetItems(test.Root).Single(item => item.Kind == ItemKind.File).Usage, 0.001);

        void Record(Workspace workspace)
        {
            for (int index = 0; index < 6; index++) workspace.RecordUse(file);
        }
    }
}
