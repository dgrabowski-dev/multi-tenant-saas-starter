using Microsoft.EntityFrameworkCore;
using TaskBoard.Data.Tenancy;

namespace TaskBoard.Data.Catalog;

/// <summary>A tenant and where its data lives. The catalog is not tenant-scoped: only the platform reads it.</summary>
public sealed class Tenant
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string Slug { get; set; }

    public required string Name { get; set; }

    public Isolation Isolation { get; set; }

    public required string Database { get; set; }

    public string? Schema { get; set; }

    /// <summary>SHA-256 of the API key. The key itself is shown once, when the tenant is created.</summary>
    public required byte[] ApiKeyHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<Tenant> Tenants => Set<Tenant>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("catalog");
        modelBuilder.Entity<Tenant>(tenant =>
        {
            tenant.HasIndex(t => t.Slug).IsUnique();
            tenant.HasIndex(t => t.ApiKeyHash).IsUnique();
            tenant.Property(t => t.Slug).HasMaxLength(30);
            tenant.Property(t => t.Name).HasMaxLength(200);
            tenant.Property(t => t.Database).HasMaxLength(128);
            tenant.Property(t => t.Schema).HasMaxLength(128);
            tenant.Property(t => t.ApiKeyHash).HasMaxLength(32);
            tenant.Property(t => t.Isolation).HasConversion<string>().HasMaxLength(20);
        });
    }
}

internal sealed class CatalogDesignTimeFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<CatalogDbContext>
{
    public CatalogDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<CatalogDbContext>().UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=TaskBoard_Design;Integrated Security=True").Options);
}
