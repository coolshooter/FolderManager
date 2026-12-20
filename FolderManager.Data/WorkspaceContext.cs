using FolderManager.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace FolderManager.Data;

/// <summary>
/// Maps the Folder Manager workspace schema to EF Core.
/// </summary>
internal sealed class WorkspaceContext(DbContextOptions<WorkspaceContext> options) : DbContext(options)
{
    internal const string CaseInsensitiveCollation = "NOCASE";

    public DbSet<ItemRecord> Items => Set<ItemRecord>();
    public DbSet<UsageRecord> Usage => Set<UsageRecord>();
    public DbSet<RelationRecord> Relations => Set<RelationRecord>();
    public DbSet<WorkspaceState> State => Set<WorkspaceState>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        var item = model.Entity<ItemRecord>();
        item.ToTable("item").HasKey(row => row.Id);
        item.Property(row => row.Path).UseCollation(CaseInsensitiveCollation);
        item.Property(row => row.Parent).UseCollation(CaseInsensitiveCollation);
        item.Property(row => row.Pin).HasDefaultValue(0);
        item.Property(row => row.Automatic).HasDefaultValue(false);
        item.HasIndex(row => row.Path, "item_path").IsUnique();
        item.HasIndex(row => row.Parent, "item_parent");
        item.HasIndex(row => row.Target, "item_target");
        item.HasIndex(row => row.Missing, "item_missing").HasFilter("missing IS NOT NULL");
        item.HasIndex(row => new { row.Parent, row.Target }, "auto_link").IsUnique()
            .HasFilter("automatic = 1");
        item.HasOne<ItemRecord>().WithMany().HasForeignKey(row => row.Target)
            .OnDelete(DeleteBehavior.Cascade);

        var relation = model.Entity<RelationRecord>();
        relation.ToTable("relation", table => table.HasCheckConstraint("relation_order", "a < b"));
        relation.HasKey(row => new { row.A, row.B });
        relation.HasIndex(row => row.B, "relation_b");
        relation.HasOne<ItemRecord>().WithMany().HasForeignKey(row => row.A).OnDelete(DeleteBehavior.Cascade);
        relation.HasOne<ItemRecord>().WithMany().HasForeignKey(row => row.B).OnDelete(DeleteBehavior.Cascade);

        var usage = model.Entity<UsageRecord>();
        usage.ToTable("usage").HasKey(row => new { row.Id, row.Day });
        usage.HasOne<ItemRecord>().WithMany().HasForeignKey(row => row.Id).OnDelete(DeleteBehavior.Cascade);

        model.Entity<WorkspaceState>().ToTable("workspace_state").HasKey(row => row.Key);

        foreach (var property in model.Model.GetEntityTypes().SelectMany(entity => entity.GetProperties()))
        {
            property.SetColumnName(property.Name.ToLowerInvariant());
        }
    }
}
