using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FolderManager.Data;

/// <summary>
/// Upgrades and opens the shared workspace database.
/// </summary>
public sealed class MetadataStore
{
    /// <summary>
    /// Specifies the default filename for the SQLite workspace database.
    /// </summary>
    public const string DefaultDatabaseFileName = "workspace.db";

    private readonly DbContextOptions<WorkspaceContext> options;

    /// <summary>
    /// Opens a workspace and applies outstanding EF Core migrations.
    /// </summary>
    public MetadataStore(string database)
    {
        options = CreateOptions(database);
        using var context = new WorkspaceContext(options);

        // The old app stored its schema generation in a SQLite header pragma.
        var legacyVersion = context.Database.SqlQueryRaw<int>("SELECT user_version FROM pragma_user_version")
            .AsEnumerable().Single();
        if (legacyVersion > 2)
        {
            throw new InvalidOperationException(
                "This workspace was created by a newer version of Folder Manager.");
        }

        // SQLite's journal mode is persistent and cannot be set within a migration transaction.
        context.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
        context.Database.Migrate();
    }

    /// <summary>
    /// Opens a metadata session, optionally reserving the writer until commit.
    /// </summary>
    internal MetadataSession Open(bool write = false) => new(new WorkspaceContext(options), write);

    /// <summary>
    /// Builds provider options shared by runtime and design-time contexts.
    /// </summary>
    internal static DbContextOptions<WorkspaceContext> CreateOptions(string database)
    {
        var connection = new SqliteConnectionStringBuilder
        {
            DataSource = database, ForeignKeys = true, DefaultTimeout = 8
        };
        return new DbContextOptionsBuilder<WorkspaceContext>().UseSqlite(connection.ToString()).Options;
    }
}
