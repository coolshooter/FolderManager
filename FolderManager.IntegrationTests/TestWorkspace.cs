using FolderManager.Core;
using FolderManager.Data;

namespace FolderManager.IntegrationTests;

/// <summary>
/// Provides isolated filesystem fixtures and metadata for workspace tests.
/// </summary>
internal sealed class TestWorkspace : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"FolderManager.Tests-{Guid.NewGuid():N}");

    /// <summary>
    /// Creates a unique test database next to a fixture filesystem.
    /// </summary>
    public TestWorkspace()
    {
        Root = new Location(Directory.CreateDirectory(Path.Combine(root, "files")).FullName);
        Workspace = new(new MetadataStore(Database), new AppSettings());
    }

    public string Database => Path.Combine(root, "test.db");
    public Location Root { get; }
    public Workspace Workspace { get; }

    /// <summary>
    /// Releases database handles and removes this test's fixture directory.
    /// </summary>
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(root, recursive: true);
    }
}
