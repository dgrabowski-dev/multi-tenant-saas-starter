using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TaskBoard.Data.Persistence;
using TaskBoard.Data.Tenancy;

namespace TaskBoard.Data.Catalog;

public sealed record CreatedTenant(Tenant Tenant, string ApiKey);

/// <summary>Creates tenants (provisioning their storage) and resolves API keys to tenants.</summary>
public sealed class TenantDirectory(CatalogDbContext catalog, TenantNaming naming, TimeProvider clock)
{
    public async Task<CreatedTenant> CreateAsync(string slug, string name, Isolation isolation, CancellationToken cancellationToken)
    {
        if (!TenantNaming.IsValidSlug(slug))
        {
            throw new ArgumentException("A tenant slug is 3 to 30 lowercase letters or digits.", nameof(slug));
        }

        if (await catalog.Tenants.AnyAsync(t => t.Slug == slug, cancellationToken))
        {
            throw new InvalidOperationException($"Tenant '{slug}' already exists.");
        }

        var apiKey = $"tb_{slug}_{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24))}";
        var tenant = new Tenant
        {
            Slug = slug,
            Name = name,
            Isolation = isolation,
            Database = naming.DatabaseFor(isolation, slug),
            Schema = TenantNaming.SchemaFor(isolation, slug),
            ApiKeyHash = Hash(apiKey),
            CreatedAt = clock.GetUtcNow(),
        };

        // Provision storage first: a catalog row pointing at storage that does not exist is worse than an unused schema.
        await ProvisionAsync(tenant, cancellationToken);

        catalog.Tenants.Add(tenant);
        try
        {
            await catalog.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw new InvalidOperationException($"Tenant '{slug}' already exists.", ex); // lost a race for the same slug
        }

        return new CreatedTenant(tenant, apiKey);
    }

    public async Task<Tenant?> FindByApiKeyAsync(string apiKey, CancellationToken cancellationToken)
    {
        var hash = Hash(apiKey);
        return await catalog.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.ApiKeyHash == hash, cancellationToken);
    }

    /// <summary>
    /// Creates or upgrades the tenant's storage. Shared-tables and schema-per-tenant tenants share a database, so two
    /// tenants created at once would both try to CREATE DATABASE. An application lock in the catalog database
    /// serialises provisioning per target database, across every instance of the app, not just this process.
    /// </summary>
    private async Task ProvisionAsync(Tenant tenant, CancellationToken cancellationToken)
    {
        await catalog.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using (var acquire = Command("sp_getapplock", tenant.Database))
            {
                acquire.Parameters.AddWithValue("@LockMode", "Exclusive");
                acquire.Parameters.AddWithValue("@LockTimeout", 120_000);
                var result = acquire.Parameters.Add(new SqlParameter("@Result", System.Data.SqlDbType.Int) { Direction = System.Data.ParameterDirection.ReturnValue });
                await acquire.ExecuteNonQueryAsync(cancellationToken);
                if ((int)result.Value < 0)
                {
                    throw new TimeoutException($"Timed out waiting to provision {tenant.Database}.");
                }
            }

            await using var db = TaskBoardDbContextOptions.Create(ContextFor(tenant));
            await db.Database.MigrateAsync(cancellationToken);
        }
        finally
        {
            await using (var release = Command("sp_releaseapplock", tenant.Database))
            {
                await release.ExecuteNonQueryAsync(CancellationToken.None);
            }

            await catalog.Database.CloseConnectionAsync();
        }
    }

    private SqlCommand Command(string procedure, string database)
    {
        var command = (SqlCommand)catalog.Database.GetDbConnection().CreateCommand();
        command.CommandType = System.Data.CommandType.StoredProcedure;
        command.CommandText = procedure;
        command.Parameters.AddWithValue("@Resource", $"provision:{database}");
        command.Parameters.AddWithValue("@LockOwner", "Session");
        return command;
    }

    public TenantContext ContextFor(Tenant tenant) =>
        new(tenant.Id, tenant.Isolation, naming.ConnectionString(tenant.Database), tenant.Schema);

    private static byte[] Hash(string apiKey) => SHA256.HashData(Encoding.UTF8.GetBytes(apiKey));
}
