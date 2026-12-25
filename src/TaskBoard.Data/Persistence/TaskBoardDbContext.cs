using Microsoft.EntityFrameworkCore;
using TaskBoard.Data.Domain;
using TaskBoard.Data.Tenancy;

namespace TaskBoard.Data.Persistence;

/// <summary>
/// The tenant's data. One class serves all three isolation modes: the tenant decides the connection string
/// and, for schema-per-tenant, the default schema. Two of the three safeguards live here:
/// a global query filter on every tenant-owned entity, and a SaveChanges guard against writes to other tenants' rows.
/// </summary>
public sealed class TaskBoardDbContext(DbContextOptions<TaskBoardDbContext> options, ITenantContext tenant) : DbContext(options)
{
    public Guid TenantId { get; } = tenant.TenantId;

    public string? Schema { get; } = tenant.Schema;

    public DbSet<Project> Projects => Set<Project>();

    public DbSet<WorkItem> WorkItems => Set<WorkItem>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampAndGuard();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampAndGuard();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        if (Schema is not null)
        {
            modelBuilder.HasDefaultSchema(Schema);
        }

        modelBuilder.Entity<Project>(project =>
        {
            project.Property(p => p.Name).HasMaxLength(200);
            project.Property(p => p.Description).HasMaxLength(2000);
            project.HasIndex(p => new { p.TenantId, p.Name });

            // Referencing the context's property makes EF Core send it as a parameter per query, not bake it into the model.
            project.HasQueryFilter(p => p.TenantId == TenantId);
        });

        modelBuilder.Entity<WorkItem>(item =>
        {
            item.Property(i => i.Title).HasMaxLength(500);
            item.HasIndex(i => new { i.TenantId, i.ProjectId });
            item.HasOne<Project>().WithMany(p => p.Items).HasForeignKey(i => i.ProjectId).OnDelete(DeleteBehavior.Cascade);
            item.HasQueryFilter(i => i.TenantId == TenantId);
        });
    }

    private void StampAndGuard()
    {
        if (TenantId == Guid.Empty)
        {
            throw new InvalidOperationException("Cannot save without a tenant.");
        }

        foreach (var entry in ChangeTracker.Entries<ITenantOwned>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.TenantId = TenantId;
            }
            else if (entry.State is EntityState.Modified or EntityState.Deleted
                && (entry.Entity.TenantId != TenantId || (Guid)entry.Property(nameof(ITenantOwned.TenantId)).OriginalValue! != TenantId))
            {
                throw new CrossTenantWriteException(entry.Entity.GetType().Name);
            }
        }
    }
}

public sealed class CrossTenantWriteException : InvalidOperationException
{
    public CrossTenantWriteException()
    {
    }

    public CrossTenantWriteException(string entity)
        : base($"Refused to change a {entity} that belongs to another tenant.")
    {
    }

    public CrossTenantWriteException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
