namespace TaskBoard.Data.Tenancy;

/// <summary>The tenant the current request acts for, and where its data lives.</summary>
public interface ITenantContext
{
    Guid TenantId { get; }

    Isolation Isolation { get; }

    string ConnectionString { get; }

    /// <summary>The schema for <see cref="Isolation.SchemaPerTenant"/>; otherwise null (dbo).</summary>
    string? Schema { get; }
}

public sealed record TenantContext(Guid TenantId, Isolation Isolation, string ConnectionString, string? Schema) : ITenantContext;

/// <summary>
/// Used when a request has no tenant. Every query then matches nothing, and the database refuses every
/// write, because <see cref="TenantId"/> is a value no tenant has.
/// </summary>
public sealed class NoTenant : ITenantContext
{
    public static readonly NoTenant Instance = new();

    public Guid TenantId => Guid.Empty;

    public Isolation Isolation => Isolation.SharedTables;

    public string ConnectionString => throw new InvalidOperationException("No tenant is set for this request.");

    public string? Schema => null;
}
