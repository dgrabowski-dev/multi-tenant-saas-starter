using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TaskBoard.Data.Tenancy;

namespace TaskBoard.Data.Persistence;

public static class TaskBoardDbContextOptions
{
    /// <summary>Configures EF Core for one tenant: its database, its schema and its session context.</summary>
    public static DbContextOptionsBuilder<TaskBoardDbContext> ForTenant(this DbContextOptionsBuilder<TaskBoardDbContext> builder, ITenantContext tenant)
    {
        builder
            .UseSqlServer(tenant.ConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", tenant.Schema ?? "dbo"))
            .ReplaceService<IModelCacheKeyFactory, TenantModelCacheKeyFactory>()
            .ReplaceService<IMigrationsAssembly, SchemaAwareMigrationsAssembly>()
            .AddInterceptors(new SessionContextInterceptor(tenant.TenantId));

        if (tenant.Schema is not null)
        {
            // The model snapshot is schema-neutral on purpose, so a tenant schema always "differs" from it.
            builder.ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning));
        }

        return builder;
    }

    public static TaskBoardDbContext Create(ITenantContext tenant) =>
        new(new DbContextOptionsBuilder<TaskBoardDbContext>().ForTenant(tenant).Options, tenant);
}

/// <summary>Lets `dotnet ef` build the schema-neutral model.</summary>
internal sealed class DesignTimeFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<TaskBoardDbContext>
{
    public TaskBoardDbContext CreateDbContext(string[] args) =>
        TaskBoardDbContextOptions.Create(new TenantContext(Guid.Empty, Isolation.SharedTables, "Server=(localdb)\\MSSQLLocalDB;Database=TaskBoard_Design;Integrated Security=True", null));
}
