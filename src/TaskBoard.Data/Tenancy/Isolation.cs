namespace TaskBoard.Data.Tenancy;

/// <summary>How a tenant's data is kept apart from other tenants'. Chosen per tenant when it is created.</summary>
public enum Isolation
{
    /// <summary>All tenants in one set of tables, told apart by a TenantId column.</summary>
    SharedTables,

    /// <summary>One database, one schema per tenant.</summary>
    SchemaPerTenant,

    /// <summary>A database per tenant.</summary>
    DatabasePerTenant,
}
