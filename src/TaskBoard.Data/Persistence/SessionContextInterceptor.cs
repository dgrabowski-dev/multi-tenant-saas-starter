using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace TaskBoard.Data.Persistence;

/// <summary>
/// The third safeguard: every time EF Core opens a connection, record the tenant in SQL Server's
/// SESSION_CONTEXT. Row-Level Security policies compare each row's TenantId with it, so even raw SQL, or SQL
/// naming another tenant's schema, sees only this tenant's rows. Pooled connections are reset between uses,
/// which clears the value.
/// </summary>
internal sealed class SessionContextInterceptor(Guid tenantId) : DbConnectionInterceptor
{
    private const string Sql = "EXEC sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = Command(connection);
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var command = Command(connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private SqlCommand Command(DbConnection connection)
    {
        var command = ((SqlConnection)connection).CreateCommand();
        command.CommandText = Sql;
        command.Parameters.Add(new SqlParameter("@tenant", System.Data.SqlDbType.UniqueIdentifier) { Value = tenantId });
        return command;
    }
}
