using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdPilot.Infrastructure.Persistence.Migrations;

/// <summary>
/// Database-level tenant isolation (spec upgrade 1). Every tenant table gets an
/// inline predicate plus a security policy with filter and block predicates, so
/// a missing SESSION_CONTEXT returns no rows and blocks every write.
/// </summary>
[DbContext(typeof(AdPilotDbContext))]
[Migration("20261128210000_RowLevelSecurity")]
public partial class RowLevelSecurity : Migration
{
    private static readonly string[] TenantTables =
    [
        "Advertisers",
        "Campaigns",
        "SpendEntries",
        "AdEvents",
        "DailyCampaignStats",
        "AttributionCredits",
        "AttributionRuns",
        "FailedEvents",
        "AuditLogs",
    ];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var table in TenantTables)
        {
            // Each CREATE FUNCTION / CREATE SECURITY POLICY is its own statement
            // because SQL Server requires it to lead its batch.
            migrationBuilder.Sql($"""
                CREATE FUNCTION dbo.fn_TenantAccess_{table}(@TenantId uniqueidentifier)
                RETURNS TABLE
                WITH SCHEMABINDING
                AS
                RETURN
                    SELECT 1 AS allowed
                    WHERE @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
                """);

            migrationBuilder.Sql($"""
                CREATE SECURITY POLICY dbo.TenantPolicy_{table}
                ADD FILTER PREDICATE dbo.fn_TenantAccess_{table}(TenantId) ON dbo.{table},
                ADD BLOCK PREDICATE dbo.fn_TenantAccess_{table}(TenantId) ON dbo.{table} AFTER INSERT,
                ADD BLOCK PREDICATE dbo.fn_TenantAccess_{table}(TenantId) ON dbo.{table} AFTER UPDATE,
                ADD BLOCK PREDICATE dbo.fn_TenantAccess_{table}(TenantId) ON dbo.{table} BEFORE UPDATE,
                ADD BLOCK PREDICATE dbo.fn_TenantAccess_{table}(TenantId) ON dbo.{table} BEFORE DELETE
                WITH (STATE = ON);
                """);
        }
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (var table in TenantTables)
        {
            migrationBuilder.Sql($"DROP SECURITY POLICY IF EXISTS dbo.TenantPolicy_{table};");
            migrationBuilder.Sql($"DROP FUNCTION IF EXISTS dbo.fn_TenantAccess_{table};");
        }
    }
}
