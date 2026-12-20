using Microsoft.EntityFrameworkCore.Design;

namespace FolderManager.Data;

/// <summary>
/// Supplies the workspace model to the EF migration tooling.
/// </summary>
internal sealed class WorkspaceContextFactory : IDesignTimeDbContextFactory<WorkspaceContext>
{
    /// <summary>
    /// Creates a design-time context without opening a user's workspace.
    /// </summary>
    public WorkspaceContext CreateDbContext(string[] args) =>
        new(MetadataStore.CreateOptions(args.FirstOrDefault() ?? MetadataStore.DefaultDatabaseFileName));
}
