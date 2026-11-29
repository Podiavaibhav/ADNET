using AdPilot.Application.Abstractions;
using AdPilot.Domain;
using AdPilot.Infrastructure.Persistence;
using AdPilot.IntegrationTests.Fixtures;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AdPilot.IntegrationTests;

[Collection(ApiCollection.Name)]
public class IsolationTests(ApiFixture fixture)
{
    private static async Task<int> ScalarAsync(string connectionString, string sql, Guid? tenantId = null)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        if (tenantId is not null)
        {
            await using var set = connection.CreateCommand();
            set.CommandText =
                "EXEC sys.sp_set_session_context @key=N'TenantId', @value=@tenant, @read_only=1;";
            set.Parameters.AddWithValue("@tenant", tenantId.Value);
            await set.ExecuteNonQueryAsync();
        }

        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<SqlException> ExpectSqlErrorAsync(
        string connectionString, string sql, Guid? tenantId = null)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        if (tenantId is not null)
        {
            await using var set = connection.CreateCommand();
            set.CommandText =
                "EXEC sys.sp_set_session_context @key=N'TenantId', @value=@tenant, @read_only=1;";
            set.Parameters.AddWithValue("@tenant", tenantId.Value);
            await set.ExecuteNonQueryAsync();
        }

        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task App_login_sees_no_business_rows_without_a_tenant_context()
    {
        // Raw SQL bypasses the EF filters, so only RLS can hide these rows.
        // Users and RefreshTokens are deliberately outside RLS: sign-in reads them
        // before a tenant is known. Every business table is protected.
        Assert.Equal(0, await ScalarAsync(fixture.AppConnection, "SELECT COUNT(*) FROM dbo.Campaigns"));
        Assert.Equal(0, await ScalarAsync(fixture.AppConnection, "SELECT COUNT(*) FROM dbo.Advertisers"));
        Assert.Equal(0, await ScalarAsync(fixture.AppConnection, "SELECT COUNT(*) FROM dbo.SpendEntries"));
        Assert.Equal(0, await ScalarAsync(fixture.AppConnection, "SELECT COUNT(*) FROM dbo.AuditLogs"));
    }

    [Fact]
    public async Task Rls_shows_only_the_session_tenant()
    {
        Assert.Equal(1, await ScalarAsync(
            fixture.AppConnection,
            $"SELECT COUNT(*) FROM dbo.Campaigns WHERE Id = '{ApiFixture.CampaignA}'",
            ApiFixture.TenantA));
        Assert.Equal(0, await ScalarAsync(
            fixture.AppConnection,
            $"SELECT COUNT(*) FROM dbo.Campaigns WHERE Id = '{ApiFixture.CampaignB}'",
            ApiFixture.TenantA));
        Assert.True(await ScalarAsync(
            fixture.AppConnection, "SELECT COUNT(*) FROM dbo.Campaigns", ApiFixture.TenantA) >= 1);
    }

    [Fact]
    public async Task Rls_blocks_writing_a_row_for_another_tenant()
    {
        var error = await ExpectSqlErrorAsync(fixture.AppConnection, $"""
            INSERT INTO dbo.Advertisers (Id, TenantId, Name, IsActive, CreatedAt)
            VALUES (NEWID(), '{ApiFixture.TenantB}', N'Smuggled', 1, SYSUTCDATETIME());
            """, ApiFixture.TenantA);

        Assert.Contains("block predicate", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Ef_interceptor_does_not_leak_a_pooled_tenant_context()
    {
        await using (var alpha = fixture.CreateDbContext(ApiFixture.TenantA))
        {
            Assert.True(await alpha.Campaigns.AnyAsync(c => c.Id == ApiFixture.CampaignA));
            Assert.False(await alpha.Campaigns.AnyAsync(c => c.Id == ApiFixture.CampaignB));
        }

        // Pooled connections keep SESSION_CONTEXT unless the interceptor clears it.
        await using (var beta = fixture.CreateDbContext(ApiFixture.TenantB))
        {
            Assert.True(await beta.Campaigns.AnyAsync(c => c.Id == ApiFixture.CampaignB));
            Assert.False(await beta.Campaigns.AnyAsync(c => c.Id == ApiFixture.CampaignA));
        }

        await using (var unscoped = fixture.CreateDbContext())
        {
            Assert.Equal(0, await unscoped.Campaigns.CountAsync());
        }
    }

    [Theory]
    [InlineData("CREATE TABLE dbo.Smuggled (Id int);")]
    [InlineData("ALTER TABLE dbo.Campaigns ADD Smuggled int NULL;")]
    [InlineData("DROP TABLE dbo.AuditLogs;")]
    [InlineData("CREATE SECURITY POLICY dbo.SmuggledPolicy ADD FILTER PREDICATE 1=0 ON dbo.Campaigns WITH (STATE = ON);")]
    [InlineData("UPDATE dbo.AuditLogs SET Action = N'tampered';")]
    [InlineData("DELETE FROM dbo.AuditLogs;")]
    public async Task App_login_is_not_a_ddl_or_audit_admin(string sql)
    {
        await ExpectSqlErrorAsync(fixture.AppConnection, sql, ApiFixture.TenantA);
    }

    [Fact]
    public async Task Db_ddladmin_alone_cannot_create_the_security_policy()
    {
        const string probe = "adpilot_ddl_probe";
        const string probePassword = "Probe_Passw0rd!2026";

        await using (var sa = new SqlConnection(new SqlConnectionStringBuilder(fixture.BootstrapConnection)
                     {
                         InitialCatalog = "AdPilotTest",
                     }.ConnectionString))
        {
            await sa.OpenAsync();
            await using var create = sa.CreateCommand();
            create.CommandText = $"""
                IF SUSER_ID(N'{probe}') IS NULL
                    CREATE LOGIN [{probe}] WITH PASSWORD = N'{probePassword}', CHECK_POLICY = OFF;
                IF DATABASE_PRINCIPAL_ID(N'{probe}') IS NULL
                    CREATE USER [{probe}] FOR LOGIN [{probe}];
                ALTER ROLE db_ddladmin ADD MEMBER [{probe}];
                """;
            await create.ExecuteNonQueryAsync();
        }

        var probeConnection = new SqlConnectionStringBuilder(fixture.MigratorConnection)
        {
            UserID = probe,
            Password = probePassword,
        }.ConnectionString;

        await using (var connection = new SqlConnection(probeConnection))
        {
            await connection.OpenAsync();
            await using var policy = connection.CreateCommand();
            policy.CommandText =
                "CREATE SECURITY POLICY dbo.ProbePolicy ADD FILTER PREDICATE dbo.fn_TenantAccess_Campaigns(TenantId) ON dbo.Campaigns WITH (STATE = ON);";
            var error = await Assert.ThrowsAsync<SqlException>(() => policy.ExecuteNonQueryAsync());
            // 229 permission denied, 15151 cannot find the object or no permission:
            // db_ddladmin alone is never enough to create a security policy.
            Assert.True(error.Number is 229 or 262 or 15151, $"unexpected error {error.Number}: {error.Message}");
            Assert.Contains("SECURITY POLICY", error.Message, StringComparison.OrdinalIgnoreCase);
        }

        // Clean the probe login so a rerun against the same container starts clean.
        // Clear the pool first: a pooled session is still logged in as the probe.
        SqlConnection.ClearAllPools();
        await using var cleanup = new SqlConnection(fixture.BootstrapConnection);
        await cleanup.OpenAsync();
        await using var drop = cleanup.CreateCommand();
        drop.CommandText = $"""
            IF SUSER_ID(N'{probe}') IS NOT NULL DROP LOGIN [{probe}];
            """;
        await drop.ExecuteNonQueryAsync();
    }
}
