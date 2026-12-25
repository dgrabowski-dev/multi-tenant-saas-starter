using System.Net;
using System.Net.Http.Json;
using TaskBoard.Data.Tenancy;

namespace TaskBoard.IntegrationTests;

public sealed class ApiTests(AppFixture app)
{
    [Fact]
    public async Task Requests_without_a_valid_api_key_are_rejected()
    {
        using var anonymous = app.Client();
        using var wrongKey = app.Client("tb_nobody_0000");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/projects", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await wrongKey.GetAsync("/projects", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task A_tenant_header_cannot_override_the_tenant_from_the_key()
    {
        var (a, b) = (await app.CreateTenantAsync(Isolation.SharedTables), await app.CreateTenantAsync(Isolation.SharedTables));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/me");
        request.Headers.Add("X-Tenant", a.Slug);
        request.Headers.Add("X-Tenant-Id", a.Id.ToString());

        var me = await (await b.Http.SendAsync(request, TestContext.Current.CancellationToken)).Content.ReadFromJsonAsync<Dictionary<string, string>>(TestContext.Current.CancellationToken);

        Assert.Equal(b.Slug, me!["tenant"]);
    }

    [Fact]
    public async Task Creating_a_tenant_needs_the_admin_key()
    {
        using var client = app.Client();
        client.DefaultRequestHeaders.Add("X-Admin-Key", "not-the-admin-key-but-long-enough-to-pass");

        var response = await client.PostAsJsonAsync("/admin/tenants", new { slug = "intruder", name = "x", isolation = "SharedTables" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("Acme")]
    [InlineData("acme]; DROP DATABASE master;--")]
    public async Task Unsafe_slugs_are_rejected_before_any_ddl_runs(string slug)
    {
        using var admin = app.Client();
        admin.DefaultRequestHeaders.Add("X-Admin-Key", AppFixture.AdminKey);

        var response = await admin.PostAsJsonAsync("/admin/tenants", new { slug, name = "x", isolation = "DatabasePerTenant" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_slug_can_only_be_taken_once()
    {
        var existing = await app.CreateTenantAsync(Isolation.SchemaPerTenant);
        using var admin = app.Client();
        admin.DefaultRequestHeaders.Add("X-Admin-Key", AppFixture.AdminKey);

        var response = await admin.PostAsJsonAsync("/admin/tenants", new { slug = existing.Slug, name = "again", isolation = "SchemaPerTenant" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Invalid_input_is_a_validation_problem()
    {
        var tenant = await app.CreateTenantAsync(Isolation.SharedTables);

        var response = await tenant.Http.PostAsJsonAsync("/projects", new { name = "" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task A_tenant_can_work_with_its_own_data_end_to_end()
    {
        var tenant = await app.CreateTenantAsync(Isolation.DatabasePerTenant);
        var ct = TestContext.Current.CancellationToken;

        var created = await (await tenant.Http.PostAsJsonAsync("/projects", new { name = "Website", description = "Relaunch" }, ct)).Content.ReadFromJsonAsync<ProjectRow>(ct);
        await tenant.Http.PostAsJsonAsync($"/projects/{created!.Id}/items", new { title = "Write copy" }, ct);
        Assert.Equal(HttpStatusCode.NoContent, (await tenant.Http.PutAsJsonAsync($"/projects/{created.Id}", new { name = "Website 2" }, ct)).StatusCode);

        var detail = await tenant.Http.GetFromJsonAsync<ProjectDetailRow>($"/projects/{created.Id}", ct);
        Assert.Equal("Website 2", detail!.Name);
        Assert.Equal(["Write copy"], detail.Items.Select(i => i.Title));

        Assert.Equal(HttpStatusCode.NoContent, (await tenant.Http.DeleteAsync($"/projects/{created.Id}", ct)).StatusCode);
        Assert.Empty((await tenant.Http.GetFromJsonAsync<List<ProjectRow>>("/projects", ct))!);
    }

    [Fact]
    public async Task Health_is_anonymous()
    {
        using var client = app.Client();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health", TestContext.Current.CancellationToken)).StatusCode);
    }
}
