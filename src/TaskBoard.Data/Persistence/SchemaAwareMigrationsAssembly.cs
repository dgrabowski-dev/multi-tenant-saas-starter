using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Internal;

namespace TaskBoard.Data.Persistence;

#pragma warning disable EF1001 // MigrationsAssembly is an internal API; replacing it is the documented way to inject into migrations.

/// <summary>Hands each migration the schema of the context that is running it.</summary>
internal sealed class SchemaAwareMigrationsAssembly : MigrationsAssembly
{
    private readonly ICurrentDbContext currentContext;

    public SchemaAwareMigrationsAssembly(
        ICurrentDbContext currentContext,
        IDbContextOptions options,
        IMigrationsIdGenerator idGenerator,
        IDiagnosticsLogger<DbLoggerCategory.Migrations> logger)
        : base(currentContext, options, idGenerator, logger)
    {
        this.currentContext = currentContext;
    }

    public override Migration CreateMigration(TypeInfo migrationClass, string activeProvider)
    {
        var migration = base.CreateMigration(migrationClass, activeProvider);
        if (migration is SchemaAwareMigration schemaAware)
        {
            schemaAware.Schema = (currentContext.Context as TaskBoardDbContext)?.Schema;
        }

        return migration;
    }
}

#pragma warning restore EF1001
