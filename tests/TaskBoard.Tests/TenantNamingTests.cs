using TaskBoard.Data.Tenancy;

namespace TaskBoard.Tests;

public sealed class TenantNamingTests
{
    private readonly TenantNaming naming = new("Server=.;Integrated Security=True", "TB");

    [Theory]
    [InlineData("acme", true)]
    [InlineData("acme2026", true)]
    [InlineData("ab", false)]
    [InlineData("Acme", false)]
    [InlineData("acme-ltd", false)]
    [InlineData("acme]; DROP DATABASE x; --", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Slugs_are_restricted_because_they_end_up_in_ddl(string? slug, bool valid)
    {
        Assert.Equal(valid, TenantNaming.IsValidSlug(slug));
    }

    [Fact]
    public void Each_isolation_mode_maps_to_its_own_database_and_schema()
    {
        Assert.Equal("TB_Shared", naming.DatabaseFor(Isolation.SharedTables, "acme"));
        Assert.Equal("TB_Schemas", naming.DatabaseFor(Isolation.SchemaPerTenant, "acme"));
        Assert.Equal("TB_T_acme", naming.DatabaseFor(Isolation.DatabasePerTenant, "acme"));
        Assert.Null(TenantNaming.SchemaFor(Isolation.SharedTables, "acme"));
        Assert.Equal("t_acme", TenantNaming.SchemaFor(Isolation.SchemaPerTenant, "acme"));
        Assert.Null(TenantNaming.SchemaFor(Isolation.DatabasePerTenant, "acme"));
    }

    [Fact]
    public void An_invalid_slug_never_reaches_a_name()
    {
        Assert.Throws<ArgumentException>(() => naming.DatabaseFor(Isolation.DatabasePerTenant, "x]--"));
    }

    [Fact]
    public void Connection_strings_point_at_the_tenant_database()
    {
        Assert.Contains("Initial Catalog=TB_T_acme", naming.ConnectionString("TB_T_acme"), StringComparison.Ordinal);
    }
}
