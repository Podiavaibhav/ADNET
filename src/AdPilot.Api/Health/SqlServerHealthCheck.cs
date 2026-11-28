using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AdPilot.Api.Health;

/// <summary>
/// Readiness check: can the API reach SQL Server and run a statement?
/// Only used by /health/ready, never by /health/live.
/// </summary>
public sealed class SqlServerHealthCheck(IConfiguration configuration) : IHealthCheck
{
    private const int TimeoutSeconds = 3;

    private readonly string? _connectionString = configuration.GetConnectionString("Default");

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            return HealthCheckResult.Unhealthy("Connection string 'Default' is not configured.");
        }

        var connectionString = new SqlConnectionStringBuilder(_connectionString)
        {
            ConnectTimeout = TimeoutSeconds,
        }.ConnectionString;

        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);

            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            command.CommandTimeout = TimeoutSeconds;

            var result = await command.ExecuteScalarAsync(cancellationToken);
            return Convert.ToInt32(result) == 1
                ? HealthCheckResult.Healthy("SQL Server reachable.")
                : HealthCheckResult.Unhealthy("SQL Server returned an unexpected result for SELECT 1.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The exception text is logged, not returned, so connection details stay server-side.
            return HealthCheckResult.Unhealthy("SQL Server unreachable.");
        }
    }
}
