using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace TaskBoard.Data.Tenancy;

/// <summary>
/// Turns a tenant slug into database and schema names. Slugs end up inside DDL (CREATE SCHEMA, CREATE DATABASE),
/// where parameters are not allowed, so they are restricted to lowercase letters and digits before they get here.
/// </summary>
public sealed partial class TenantNaming(string serverConnectionString, string prefix = "TaskBoard")
{
    public string Prefix => prefix;

    public string CatalogDatabase => $"{prefix}_Catalog";

    public string SharedDatabase => $"{prefix}_Shared";

    public string SchemasDatabase => $"{prefix}_Schemas";

    public static bool IsValidSlug(string? slug) => slug is not null && SlugPattern().IsMatch(slug);

    public string DatabaseFor(Isolation isolation, string slug) => (isolation, Require(slug)) switch
    {
        (Isolation.SharedTables, _) => SharedDatabase,
        (Isolation.SchemaPerTenant, _) => SchemasDatabase,
        (Isolation.DatabasePerTenant, var s) => $"{prefix}_T_{s}",
        _ => throw new ArgumentOutOfRangeException(nameof(isolation)),
    };

    public static string? SchemaFor(Isolation isolation, string slug) =>
        isolation == Isolation.SchemaPerTenant ? $"t_{Require(slug)}" : null;

    public string ConnectionString(string database) =>
        new SqlConnectionStringBuilder(serverConnectionString) { InitialCatalog = database }.ConnectionString;

    private static string Require(string slug) =>
        IsValidSlug(slug) ? slug : throw new ArgumentException("A tenant slug is 3 to 30 lowercase letters or digits.", nameof(slug));

    [GeneratedRegex("^[a-z0-9]{3,30}$")]
    private static partial Regex SlugPattern();
}
