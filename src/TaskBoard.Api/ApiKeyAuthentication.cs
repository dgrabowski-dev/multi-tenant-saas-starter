using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using TaskBoard.Data.Catalog;
using TaskBoard.Data.Tenancy;

namespace TaskBoard.Api;

/// <summary>
/// Authenticates a tenant by its API key. The tenant comes from the credential, never from a header or route
/// value the caller chooses.
/// </summary>
public sealed class ApiKeyAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, TenantDirectory directory)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiKey";
    public const string Header = "X-Api-Key";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(Header, out var values) || values.ToString() is not { Length: > 0 } key)
        {
            return AuthenticateResult.NoResult();
        }

        if (await directory.FindByApiKeyAsync(key, Context.RequestAborted) is not { } tenant)
        {
            return AuthenticateResult.Fail("Unknown API key.");
        }

        var identity = new ClaimsIdentity(
            [
                new Claim(TenantClaims.Id, tenant.Id.ToString()),
                new Claim(TenantClaims.Slug, tenant.Slug),
                new Claim(TenantClaims.Isolation, tenant.Isolation.ToString()),
                new Claim(TenantClaims.Database, tenant.Database),
                .. tenant.Schema is null ? Array.Empty<Claim>() : [new Claim(TenantClaims.Schema, tenant.Schema)],
            ],
            SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}

public static class TenantClaims
{
    public const string Id = "tenant_id";
    public const string Slug = "tenant_slug";
    public const string Isolation = "tenant_isolation";
    public const string Database = "tenant_database";
    public const string Schema = "tenant_schema";

    /// <summary>The tenant of an authenticated request, or <see cref="NoTenant"/>.</summary>
    public static ITenantContext FromUser(ClaimsPrincipal? user, TenantNaming naming) =>
        user?.FindFirstValue(Id) is { } id
            ? new TenantContext(
                Guid.Parse(id),
                Enum.Parse<Data.Tenancy.Isolation>(user.FindFirstValue(Isolation)!),
                naming.ConnectionString(user.FindFirstValue(Database)!),
                user.FindFirstValue(Schema))
            : NoTenant.Instance;
}
