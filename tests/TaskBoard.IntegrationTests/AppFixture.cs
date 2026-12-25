using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using TaskBoard.Api;
using TaskBoard.Data.Tenancy;
using Testcontainers.MsSql;

[assembly: AssemblyFixture(typeof(TaskBoard.IntegrationTests.AppFixture))]

namespace TaskBoard.IntegrationTests;

/// <summary>
/// The API against a real SQL Server: a container by default, or the server in TASKBOARD_TEST_SQLSERVER
/// (for example LocalDB). Every database this run creates shares a unique prefix and is dropped at the end.
/// </summary>
public sealed class AppFixture : IAsyncLifetime
{
    public const string AdminKey = "test-admin-key-that-is-at-least-32-chars";

    private MsSqlContainer? container;
    private WebApplicationFactory<Program>? factory;
    private int tenantCounter;

    public string Prefix { get; } = $"TBTest{Guid.NewGuid():N}"[..20];

    public string Server { get; private set; } = "";

    public TenantNaming Naming { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        Server = Environment.GetEnvironmentVariable("TASKBOARD_TEST_SQLSERVER") ?? "";
        if (string.IsNullOrWhiteSpace(Server))
        {
            container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
            await container.StartAsync();
            Server = new SqlConnectionStringBuilder(container.GetConnectionString()) { InitialCatalog = "" }.ConnectionString;
        }

        Naming = new TenantNaming(Server, Prefix);
        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:SqlServer", Server);
            builder.UseSetting("TaskBoard:DatabasePrefix", Prefix);
            builder.UseSetting("TaskBoard:AdminKey", AdminKey);
        });
        _ = factory.Server; // start the host, which migrates the catalog
    }

    public HttpClient Client(string? apiKey = null)
    {
        var client = factory!.CreateClient();
        if (apiKey is not null)
        {
            client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        }

        return client;
    }

    /// <summary>Creates a tenant through the admin API and returns a client authenticated as it.</summary>
    public async Task<TestTenant> CreateTenantAsync(Isolation isolation)
    {
        var slug = $"t{Interlocked.Increment(ref tenantCounter)}{isolation.ToString()[..2].ToLowerInvariant()}";
        using var admin = Client();
        admin.DefaultRequestHeaders.Add("X-Admin-Key", AdminKey);
        var response = await admin.PostAsJsonAsync("/admin/tenants", new { slug, name = $"Tenant {slug}", isolation = isolation.ToString() });
        response.EnsureSuccessStatusCode();
        var created = (await response.Content.ReadFromJsonAsync<TenantCreated>(Json.Options))!;
        return new TestTenant(created.Id, slug, isolation, created.ApiKey, Client(created.ApiKey), Naming.DatabaseFor(isolation, slug), TenantNaming.SchemaFor(isolation, slug));
    }

    public async ValueTask DisposeAsync()
    {
        if (factory is not null)
        {
            await factory.DisposeAsync();
        }

        if (container is not null)
        {
            await container.DisposeAsync();
            return;
        }

        // Shared server: drop everything this run created.
        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(Server);
        await connection.OpenAsync();
        var databases = new List<string>();
        await using (var list = new SqlCommand("SELECT name FROM sys.databases WHERE name LIKE @prefix + '%'", connection))
        {
            list.Parameters.AddWithValue("@prefix", Prefix);
            await using var reader = await list.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                databases.Add(reader.GetString(0));
            }
        }

        foreach (var name in databases)
        {
            await using var drop = new SqlCommand($"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}];", connection);
            await drop.ExecuteNonQueryAsync();
        }
    }
}

public sealed record TestTenant(Guid Id, string Slug, Isolation Isolation, string ApiKey, HttpClient Http, string Database, string? Schema)
{
    public TenantContext Context(TenantNaming naming) => new(Id, Isolation, naming.ConnectionString(Database), Schema);
}

internal static class Json
{
    public static readonly System.Text.Json.JsonSerializerOptions Options = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };
}
