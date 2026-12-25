using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskBoard.Data.Persistence.Migrations
{
    /// <summary>
    /// Row-Level Security: SQL Server itself filters and blocks rows whose TenantId differs from the tenant in
    /// SESSION_CONTEXT (set by SessionContextInterceptor). Hand-written; EF Core has no API for security policies.
    /// Applied in every isolation mode, so a bug in the app's filters, or raw SQL naming another tenant's schema,
    /// still cannot read or write across tenants.
    /// </summary>
    [DbContext(typeof(TaskBoardDbContext))]
    [Migration("20261219010000_AddRowLevelSecurity")]
    public partial class AddRowLevelSecurity : SchemaAwareMigration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"""
                CREATE FUNCTION {Quoted}.fn_TenantAccess(@TenantId uniqueidentifier)
                RETURNS TABLE WITH SCHEMABINDING
                AS RETURN SELECT 1 AS Allowed
                WHERE @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
                """);

            migrationBuilder.Sql($"""
                CREATE SECURITY POLICY {Quoted}.TenantIsolation
                    ADD FILTER PREDICATE {Quoted}.fn_TenantAccess(TenantId) ON {Quoted}.Projects,
                    ADD BLOCK PREDICATE {Quoted}.fn_TenantAccess(TenantId) ON {Quoted}.Projects AFTER INSERT,
                    ADD BLOCK PREDICATE {Quoted}.fn_TenantAccess(TenantId) ON {Quoted}.Projects AFTER UPDATE,
                    ADD FILTER PREDICATE {Quoted}.fn_TenantAccess(TenantId) ON {Quoted}.WorkItems,
                    ADD BLOCK PREDICATE {Quoted}.fn_TenantAccess(TenantId) ON {Quoted}.WorkItems AFTER INSERT,
                    ADD BLOCK PREDICATE {Quoted}.fn_TenantAccess(TenantId) ON {Quoted}.WorkItems AFTER UPDATE
                WITH (STATE = ON);
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"DROP SECURITY POLICY {Quoted}.TenantIsolation;");
            migrationBuilder.Sql($"DROP FUNCTION {Quoted}.fn_TenantAccess;");
        }
    }
}
