using System.Text;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdPilot.Infrastructure.Persistence.Migrations;

/// <summary>
/// Grants for the runtime login. The app can read everything in the schema,
/// insert and update the tables it owns, delete only its own transient rows, and
/// can never touch audit history or change the schema or a security policy.
/// The grants are conditional so an integration-test database without the
/// provisioned login still migrates.
/// </summary>
[DbContext(typeof(AdPilotDbContext))]
[Migration("20261128210100_LeastPrivilegeGrants")]
public partial class LeastPrivilegeGrants : Migration
{
    private const string App = "adpilot_app";

    private static readonly string[] Tables =
    [
        "Tenants", "Users", "RefreshTokens", "ApiKeys", "Advertisers", "Campaigns",
        "SpendEntries", "AdEvents", "DailyCampaignStats", "AttributionCredits",
        "AttributionRuns", "FailedEvents", "AuditLogs",
    ];

    private static readonly string[] InsertTables =
    [
        "Users", "RefreshTokens", "ApiKeys", "Advertisers", "Campaigns", "SpendEntries",
        "AdEvents", "DailyCampaignStats", "AttributionCredits", "AttributionRuns",
        "FailedEvents", "AuditLogs",
    ];

    private static readonly string[] UpdateTables =
    [
        "Users", "RefreshTokens", "ApiKeys", "Advertisers", "Campaigns",
        "DailyCampaignStats", "AttributionRuns", "FailedEvents",
    ];

    private static readonly string[] DeleteTables = ["Campaigns", "AttributionCredits"];

    private static readonly string[] PredicateTables =
    [
        "Advertisers", "Campaigns", "SpendEntries", "AdEvents", "DailyCampaignStats",
        "AttributionCredits", "AttributionRuns", "FailedEvents", "AuditLogs",
    ];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        var sql = new StringBuilder();
        sql.AppendLine($"IF DATABASE_PRINCIPAL_ID(N'{App}') IS NOT NULL");
        sql.AppendLine("BEGIN");

        foreach (var table in Tables)
        {
            sql.AppendLine($"    GRANT SELECT ON dbo.[{table}] TO [{App}];");
        }

        foreach (var table in InsertTables)
        {
            sql.AppendLine($"    GRANT INSERT ON dbo.[{table}] TO [{App}];");
        }

        foreach (var table in UpdateTables)
        {
            sql.AppendLine($"    GRANT UPDATE ON dbo.[{table}] TO [{App}];");
        }

        foreach (var table in DeleteTables)
        {
            sql.AppendLine($"    GRANT DELETE ON dbo.[{table}] TO [{App}];");
        }

        foreach (var table in PredicateTables)
        {
            sql.AppendLine($"    GRANT SELECT ON dbo.fn_TenantAccess_{table} TO [{App}];");
        }

        // Audit history is append-only for the runtime login.
        sql.AppendLine($"    DENY UPDATE, DELETE ON dbo.[AuditLogs] TO [{App}];");

        // No schema or security-policy changes from the runtime login, even if a
        // broader role is granted later by mistake. DELIBERATELY no DENY on
        // ALTER/CONTROL at schema scope: a schema-level DENY of CONTROL also denies
        // the SELECT it covers, and outranks the object GRANTs above (it made the
        // app login unable to read a single row). The app has no schema permission
        // granted at all, so DDL still fails without it.
        sql.AppendLine($"    DENY CREATE TABLE, CREATE VIEW, CREATE PROCEDURE, CREATE FUNCTION TO [{App}];");
        sql.AppendLine($"    DENY ALTER ANY SECURITY POLICY, ALTER ANY SCHEMA, ALTER ANY USER TO [{App}];");
        sql.AppendLine("END;");

        migrationBuilder.Sql(sql.ToString());
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql($"IF DATABASE_PRINCIPAL_ID(N'{App}') IS NOT NULL EXEC(N'DROP USER [{App}]');");
    }
}
