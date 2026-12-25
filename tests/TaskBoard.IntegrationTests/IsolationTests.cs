using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TaskBoard.Data.Persistence;
using TaskBoard.Data.Tenancy;

namespace TaskBoard.IntegrationTests;

/// <summary>
/// The core promise: one tenant can never read or change another's data. Every test runs once per isolation mode.
/// </summary>
public sealed class IsolationTests(AppFixture app)
{
    public static TheoryData<Isolation> Modes => [Isolation.SharedTables, Isolation.SchemaPerTenant, Isolation.DatabasePerTenant];

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task A_tenant_sees_only_its_own_projects(Isolation mode)
    {
        var (a, b) = (await app.CreateTenantAsync(mode), await app.CreateTenantAsync(mode));
        await CreateProjectAsync(a, "Alpha launch plan");
        await CreateProjectAsync(b, "Beta roadmap");

        var seenByB = await b.Http.GetFromJsonAsync<List<ProjectRow>>("/projects", TestContext.Current.CancellationToken);

        Assert.Equal(["Beta roadmap"], seenByB!.Select(p => p.Name));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task Another_tenants_id_is_indistinguishable_from_a_missing_one(Isolation mode)
    {
        var (a, b) = (await app.CreateTenantAsync(mode), await app.CreateTenantAsync(mode));
        var id = await CreateProjectAsync(a, "Secret project");
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(HttpStatusCode.NotFound, (await b.Http.GetAsync($"/projects/{id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Http.PutAsJsonAsync($"/projects/{id}", new { name = "Hijacked" }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Http.PostAsJsonAsync($"/projects/{id}/items", new { title = "Planted" }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Http.DeleteAsync($"/projects/{id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Http.GetAsync($"/projects/{Guid.CreateVersion7()}", ct)).StatusCode);

        // And A's project is untouched.
        var project = await a.Http.GetFromJsonAsync<ProjectDetailRow>($"/projects/{id}", ct);
        Assert.Equal("Secret project", project!.Name);
        Assert.Empty(project.Items);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task Search_never_returns_another_tenants_matches(Isolation mode)
    {
        var (a, b) = (await app.CreateTenantAsync(mode), await app.CreateTenantAsync(mode));
        var id = await CreateProjectAsync(a, "Quarterly accounts");
        await a.Http.PostAsJsonAsync($"/projects/{id}/items", new { title = "Quarterly VAT return" }, TestContext.Current.CancellationToken);

        var result = await b.Http.GetFromJsonAsync<SearchRow>("/search?q=Quarterly", TestContext.Current.CancellationToken);

        Assert.Empty(result!.Projects);
        Assert.Empty(result.Items);
    }

    /// <summary>
    /// Raw SQL that names the other tenant's table explicitly (its database and schema). The app's filters do
    /// not apply to raw SQL, and in schema- and database-per-tenant modes the login can reach the other tenant's
    /// tables, so this is the case Row-Level Security is there for.
    /// </summary>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task Raw_sql_naming_another_tenants_table_returns_nothing(Isolation mode)
    {
        var (a, b) = (await app.CreateTenantAsync(mode), await app.CreateTenantAsync(mode));
        await CreateProjectAsync(a, "Payroll");
        // Identifiers cannot be parameters; these come from validated slugs.
        var countOtherTable = "SELECT COUNT(*) AS Value FROM " + $"[{a.Database}].[{a.Schema ?? "dbo"}].[Projects]";

        await using var asB = TaskBoardDbContextOptions.Create(b.Context(app.Naming));
        var visible = await asB.Database.SqlQueryRaw<int>(countOtherTable).SingleAsync(TestContext.Current.CancellationToken);

        await using var asA = TaskBoardDbContextOptions.Create(a.Context(app.Naming));
        var own = await asA.Database.SqlQueryRaw<int>(countOtherTable).SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, visible);
        Assert.Equal(1, own);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task The_database_refuses_rows_written_for_another_tenant(Isolation mode)
    {
        var (a, b) = (await app.CreateTenantAsync(mode), await app.CreateTenantAsync(mode));
        var table = $"[{b.Database}].[{b.Schema ?? "dbo"}].[Projects]";

        // Acting as A, try to insert a row labelled as B's straight into B's table, bypassing EF Core.
        await using var asA = TaskBoardDbContextOptions.Create(a.Context(app.Naming));
        var error = await Assert.ThrowsAsync<SqlException>(() =>
            asA.Database.ExecuteSqlAsync(Insert(table, b.Id), TestContext.Current.CancellationToken));

        Assert.Contains("block predicate", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_connection_without_a_tenant_sees_no_rows_at_all()
    {
        var a = await app.CreateTenantAsync(Isolation.SharedTables);
        await CreateProjectAsync(a, "Anything");

        // A plain connection: no interceptor, so no SESSION_CONTEXT. Row-Level Security denies by default.
        await using var connection = new SqlConnection(app.Naming.ConnectionString(a.Database));
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var count = new SqlCommand("SELECT COUNT(*) FROM dbo.Projects", connection);

        Assert.Equal(0, (int)(await count.ExecuteScalarAsync(TestContext.Current.CancellationToken))!);
    }

    [Fact]
    public async Task Tenants_in_different_modes_coexist_without_seeing_each_other()
    {
        var tenants = new[]
        {
            await app.CreateTenantAsync(Isolation.SharedTables),
            await app.CreateTenantAsync(Isolation.SchemaPerTenant),
            await app.CreateTenantAsync(Isolation.DatabasePerTenant),
        };
        foreach (var t in tenants)
        {
            await CreateProjectAsync(t, $"Project of {t.Slug}");
        }

        foreach (var t in tenants)
        {
            var projects = await t.Http.GetFromJsonAsync<List<ProjectRow>>("/projects", TestContext.Current.CancellationToken);
            Assert.Equal([$"Project of {t.Slug}"], projects!.Select(p => p.Name));
        }
    }

    /// <summary>The table name is ours (built from validated slugs); the tenant id goes in as a parameter.</summary>
    private static FormattableString Insert(string table, Guid tenant) =>
        System.Runtime.CompilerServices.FormattableStringFactory.Create(
            "INSERT INTO " + table + " (Id, TenantId, Name, CreatedAt) VALUES (NEWID(), {0}, N'Planted', SYSDATETIMEOFFSET())", tenant);

    private static async Task<Guid> CreateProjectAsync(TestTenant tenant, string name)
    {
        var response = await tenant.Http.PostAsJsonAsync("/projects", new { name }, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProjectRow>(TestContext.Current.CancellationToken))!.Id;
    }
}

public sealed record ProjectRow(Guid Id, string Name, string? Description, int Items, int Done);

public sealed record ProjectDetailRow(Guid Id, string Name, List<ItemRow> Items);

public sealed record ItemRow(Guid Id, string Title, bool Done);

public sealed record SearchRow(List<Guid> Projects, List<object> Items);
