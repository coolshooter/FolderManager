using FolderManager.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.IntegrationTests;

/// <summary>
/// Verifies EF schema creation and adoption of existing SQLite workspaces.
/// </summary>
[TestClass]
public sealed class WorkspaceMigrationTests : IDisposable
{
    private readonly string database = Path.Combine(Path.GetTempPath(),
        $"FolderManager-{Guid.NewGuid():N}.db");

    /// <summary>
    /// A new database and subsequent opens use the EF migration history.
    /// </summary>
    [TestMethod]
    public void NewWorkspaceUsesEfMigrations()
    {
        // Arrange
        using var context = new WorkspaceContext(MetadataStore.CreateOptions(database));

        // Act
        _ = new MetadataStore(database);
        _ = new MetadataStore(database);

        // Assert
        Assert.AreEqual(1, context.Database.GetAppliedMigrations().Count());
        Assert.IsFalse(context.Database.GetPendingMigrations().Any());
        Assert.IsFalse(context.Database.HasPendingModelChanges());
        Assert.AreEqual(0, context.Items.Count());
    }

    /// <summary>
    /// Two instances can open a previously unmigrated workspace concurrently.
    /// </summary>
    [TestMethod]
    public async Task ConcurrentFirstOpenAppliesMigrationOnce()
    {
        // Arrange
        using var context = new WorkspaceContext(MetadataStore.CreateOptions(database));

        // Act
        await Task.WhenAll(Task.Run(() => new MetadataStore(database)),
            Task.Run(() => new MetadataStore(database)));

        // Assert
        Assert.AreEqual(1, context.Database.GetAppliedMigrations().Count());
    }

    /// <summary>
    /// Both legacy versions keep item IDs, links, relationships, usage and scan state.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void LegacyWorkspacePreservesData(bool versionTwo)
    {
        // Arrange
        using var context = new WorkspaceContext(MetadataStore.CreateOptions(database));
        context.Database.ExecuteSqlRaw("""
            CREATE TABLE item (
                id TEXT PRIMARY KEY, kind INTEGER NOT NULL, name TEXT NOT NULL,
                path TEXT COLLATE NOCASE UNIQUE, parent TEXT COLLATE NOCASE,
                target TEXT REFERENCES item(id) ON DELETE CASCADE,
                pin INTEGER NOT NULL DEFAULT 0, automatic INTEGER NOT NULL DEFAULT 0,
                modified INTEGER, missing INTEGER, fingerprint TEXT
            );
            CREATE INDEX item_parent ON item(parent);
            CREATE INDEX item_target ON item(target);
            CREATE UNIQUE INDEX auto_link ON item(parent, target) WHERE automatic = 1;
            CREATE TABLE relation (
                a TEXT REFERENCES item(id) ON DELETE CASCADE,
                b TEXT REFERENCES item(id) ON DELETE CASCADE,
                PRIMARY KEY(a,b), CHECK(a < b)
            );
            CREATE INDEX relation_b ON relation(b);
            CREATE TABLE usage (
                id TEXT REFERENCES item(id) ON DELETE CASCADE, day INTEGER NOT NULL, weight REAL NOT NULL,
                PRIMARY KEY(id,day)
            );
            INSERT INTO item (id, kind, name, path, fingerprint) VALUES ('file', 1, 'Log', 'disk', 'saved');
            INSERT INTO item (id, kind, name, parent, target, pin, automatic)
                VALUES ('link', 4, 'Pinned log', 'home:', 'file', 2, 1);
            INSERT INTO relation VALUES ('file', 'link');
            INSERT INTO usage VALUES ('file', 100, 7.5);
            PRAGMA user_version=1;
            """);
        if (versionTwo)
        {
            context.Database.ExecuteSqlRaw("""
                CREATE INDEX item_missing ON item(missing) WHERE missing IS NOT NULL;
                CREATE TABLE workspace_state (key TEXT PRIMARY KEY, value INTEGER NOT NULL);
                INSERT INTO workspace_state VALUES ('last_scan', 123);
                PRAGMA user_version=2;
                """);
        }

        // Act
        var store = new MetadataStore(database);
        _ = new MetadataStore(database);

        // Assert
        using var read = store.Open();
        var link = read.Find("link")!;
        Assert.AreEqual(2, link.Item.Pin);
        Assert.IsTrue(link.Item.Automatic);
        Assert.AreEqual("saved", link.Target?.Fingerprint);
        Assert.AreEqual("link", read.Related("file").Single().Item.Id);
        Assert.AreEqual(7.5, read.CurrentUsage(100).Single().Weight);
        var scanDay = context.State.Select(row => (long?)row.Value).SingleOrDefault();
        Assert.AreEqual(versionTwo ? 123L : null, scanDay);
        Assert.AreEqual(1, context.Database.GetAppliedMigrations().Count());

        using var write = store.Open(write: true);
        write.DeleteItems(["file"]);
        write.Commit();
        Assert.AreEqual(0, context.Items.Count());
        Assert.AreEqual(0, context.Relations.Count());
        Assert.AreEqual(0, context.Usage.Count());
    }

    /// <summary>
    /// Releases this test database and deletes the disposable file.
    /// </summary>
    public void Dispose()
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = database, ForeignKeys = true, DefaultTimeout = 8
        }.ToString());
        SqliteConnection.ClearPool(connection);
        File.Delete(database);
    }
}
