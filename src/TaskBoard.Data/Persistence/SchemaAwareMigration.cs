using Microsoft.EntityFrameworkCore.Migrations;

namespace TaskBoard.Data.Persistence;

/// <summary>
/// A migration written against <see cref="Schema"/> instead of a fixed schema, so the same migrations create
/// and upgrade dbo (shared tables, database per tenant) and every tenant schema.
/// </summary>
public abstract class SchemaAwareMigration : Migration
{
    /// <summary>The target schema, or null for the database's default (dbo).</summary>
    public string? Schema { get; set; }

    /// <summary>The schema name for raw SQL, bracket-quoted.</summary>
    protected string Quoted => $"[{(Schema ?? "dbo").Replace("]", "]]", StringComparison.Ordinal)}]";
}
