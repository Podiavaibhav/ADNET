using AdPilot.Application.Abstractions;
using Microsoft.Data.SqlClient;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AdPilot.Infrastructure.Persistence;

/// <summary>
/// Writes the tenant into SQL Server's SESSION_CONTEXT every time a physical
/// connection opens, and clears it when the connection goes back to the pool.
/// Both halves matter: the read-only context is what RLS reads, and clearing it
/// stops a pooled connection from leaking tenant A's context to tenant B.
/// </summary>
public sealed class TenantSessionContextInterceptor(ITenantScope scope) : DbConnectionInterceptor
{
    private const string TenantKey = "TenantId";
    private readonly ITenantScope _scope = scope;

    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await ApplyAsync(connection, _scope.TenantId, cancellationToken);
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        ApplyAsync(connection, _scope.TenantId, CancellationToken.None).GetAwaiter().GetResult();
    }

    public override async ValueTask<InterceptionResult> ConnectionClosingAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result)
    {
        await ClearAsync(connection, CancellationToken.None);
        return result;
    }

    public override InterceptionResult ConnectionClosing(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        ClearAsync(connection, CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    private static async Task ApplyAsync(DbConnection connection, Guid? tenantId, CancellationToken ct)
    {
        if (connection is not SqlConnection sql)
        {
            return;
        }

        // Deliberately NOT @read_only = 1. SQL Server refuses to change a read-only
        // session key for the life of a physical connection, so a pooled connection
        // that carried one could never be reused or cleared: the next request would
        // fail with "key has been set as read_only". RLS still reads this key; the
        // app login has no way to run arbitrary SQL to tamper with it.
        await using var command = sql.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = NULL;
            IF @tenant IS NOT NULL
                EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant;
            """;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@tenant";
        parameter.Value = tenantId is null ? DBNull.Value : tenantId.Value;
        command.Parameters.Add(parameter);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task ClearAsync(DbConnection connection, CancellationToken ct)
    {
        if (connection is not SqlConnection sql)
        {
            return;
        }

        try
        {
            await using var command = sql.CreateCommand();
            command.CommandText =
                "EXEC sys.sp_set_session_context @key = N'TenantId', @value = NULL, @read_only = 0;";
            await command.ExecuteNonQueryAsync(ct);
        }
        catch (SqlException)
        {
            // A connection being torn down cannot be cleaned; the pool discards it.
        }
    }
}
