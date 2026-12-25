using Microsoft.EntityFrameworkCore;
using TaskBoard.Data.Domain;
using TaskBoard.Data.Persistence;
using TaskBoard.Data.Tenancy;

namespace TaskBoard.Tests;

/// <summary>Checks that need a model but no database: nothing here opens a connection.</summary>
public sealed class DbContextTests
{
    private const string Unused = "Server=unused;Database=unused;Integrated Security=True";
    private static readonly Guid TenantA = Guid.CreateVersion7();
    private static readonly Guid TenantB = Guid.CreateVersion7();

    private static TaskBoardDbContext Context(Guid tenant, string? schema = null) =>
        TaskBoardDbContextOptions.Create(new TenantContext(tenant, schema is null ? Isolation.SharedTables : Isolation.SchemaPerTenant, Unused, schema));

    [Fact]
    public void Each_tenant_schema_gets_its_own_model()
    {
        using var a = Context(TenantA, "t_alpha");
        using var b = Context(TenantB, "t_beta");
        using var shared = Context(TenantA);

        Assert.Equal("t_alpha", a.Model.GetDefaultSchema());
        Assert.Equal("t_beta", b.Model.GetDefaultSchema());
        Assert.Null(shared.Model.GetDefaultSchema());
    }

    [Fact]
    public void Queries_filter_by_the_current_tenant()
    {
        using var db = Context(TenantA);

        // Every tenant-owned entity must be filtered; listing them here makes a new entity without a filter fail this test.
        var owned = db.Model.GetEntityTypes().Where(t => typeof(ITenantOwned).IsAssignableFrom(t.ClrType)).Select(t => t.ClrType).ToHashSet();
        Assert.Equal([typeof(Project), typeof(WorkItem)], owned);

        Assert.Contains("[p].[TenantId] = @", db.Projects.Where(p => p.Name == "x").ToQueryString(), StringComparison.Ordinal);
        Assert.Contains("[w].[TenantId] = @", db.WorkItems.Where(w => w.Title == "x").ToQueryString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Added_rows_are_stamped_with_the_current_tenant()
    {
        using var db = Context(TenantA);
        var project = new Project { Name = "x", TenantId = TenantB }; // a caller trying to plant data in tenant B

        db.Projects.Add(project);
        InvokeGuard(db);

        Assert.Equal(TenantA, project.TenantId);
    }

    [Fact]
    public void Changing_another_tenants_row_is_refused_before_any_sql_is_sent()
    {
        using var db = Context(TenantA);
        db.Projects.Attach(new Project { Name = "theirs", TenantId = TenantB }).State = EntityState.Modified;

        Assert.Throws<CrossTenantWriteException>(() => db.SaveChanges());
    }

    [Fact]
    public void Moving_a_row_to_another_tenant_is_refused()
    {
        using var db = Context(TenantA);
        var project = new Project { Name = "mine", TenantId = TenantA };
        db.Projects.Attach(project);
        project.TenantId = TenantB;

        Assert.Throws<CrossTenantWriteException>(() => db.SaveChanges());
    }

    [Fact]
    public void Saving_without_a_tenant_is_refused()
    {
        using var db = new TaskBoardDbContext(new DbContextOptionsBuilder<TaskBoardDbContext>().UseSqlServer(Unused).Options, NoTenant.Instance);
        db.Projects.Add(new Project { Name = "x" });

        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }

    private static void InvokeGuard(TaskBoardDbContext db)
    {
        // SaveChanges would connect; the guard runs first, so call it the same way SaveChanges does.
        typeof(TaskBoardDbContext).GetMethod("StampAndGuard", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(db, null);
    }
}
