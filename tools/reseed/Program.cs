using AdPilot.Application.Abstractions;
using AdPilot.Infrastructure.Persistence;
using AdPilot.Infrastructure.Setup;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

var masterConnStr = Environment.GetEnvironmentVariable("MASTER_CONN")
    ?? throw new Exception("MASTER_CONN not set");
var dbConnStr = Environment.GetEnvironmentVariable("DB_CONN")
    ?? throw new Exception("DB_CONN not set");
var dbName = Environment.GetEnvironmentVariable("DB_NAME")
    ?? new SqlConnectionStringBuilder(dbConnStr).InitialCatalog;

// Never ALTER or DROP an existing database here. On RDS for SQL Server a login
// is db_owner only of the databases it created itself: for any other database
// ALTER/DROP DATABASE fails with error 5011 ("User does not have permission to
// alter database"), which is what the previous version hit. Creating a new
// database is allowed by CREATE ANY DATABASE, and the creator is db_owner of it.
var master = new SqlConnectionStringBuilder(masterConnStr) { InitialCatalog = "master" };
var masterDbConn = master.ConnectionString;
var dbExists = false;

Console.WriteLine($"==> Checking database [{dbName}] on {master.DataSource}...");
await using (var conn = new SqlConnection(masterDbConn))
{
    await conn.OpenAsync();

    await using (var probe = conn.CreateCommand())
    {
        probe.CommandText = "SELECT CASE WHEN DB_ID(@name) IS NULL THEN 0 ELSE 1 END;";
        probe.Parameters.AddWithValue("@name", dbName);
        dbExists = Convert.ToInt32(await probe.ExecuteScalarAsync()) == 1;
    }

    if (!dbExists)
    {
        Console.WriteLine($"  Creating database [{dbName}]...");
        await using var create = conn.CreateCommand();
        create.CommandTimeout = 120;
        create.CommandText = $"CREATE DATABASE [{dbName.Replace("]", "]]")}];";
        await create.ExecuteNonQueryAsync();
    }
    else
    {
        Console.WriteLine($"  [{dbName}] already exists; leaving it in place.");
    }
}

// A database created by another principal (for example one restored from a
// snapshot, or created by the RDS master user) grants this login nothing, so
// fail early with the exact grant that is missing instead of a wall of SQL errors.
Console.WriteLine("==> Checking permissions inside the database...");
await using (var conn = new SqlConnection(dbConnStr))
{
    await conn.OpenAsync();
    await using var check = conn.CreateCommand();
    check.CommandText = """
        SELECT SUSER_SNAME(), USER_NAME(),
               HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'CREATE TABLE'),
               IS_MEMBER('db_owner');
        """;
    await using var reader = await check.ExecuteReaderAsync();
    await reader.ReadAsync();
    var login = reader.GetString(0);
    var user = reader.IsDBNull(1) ? "(unmapped)" : reader.GetString(1);
    var canCreate = !reader.IsDBNull(2) && Convert.ToInt32(reader.GetValue(2)) == 1;
    var isOwner = !reader.IsDBNull(3) && Convert.ToInt32(reader.GetValue(3)) == 1;

    if (!canCreate || !isOwner)
    {
        throw new InvalidOperationException(
            $"Login [{login}] (database user [{user}]) is not db_owner of [{dbName}], so migrations and "
            + "seeding would fail. On RDS a login owns only databases it created itself. Either:\n"
            + $"  * re-run with a brand-new database name, e.g. DB_NAME={dbName}Live, or\n"
            + $"  * have the RDS master user run this once inside [{dbName}]: "
            + $"ALTER ROLE db_owner ADD MEMBER [{login}];\n"
            + $"    (master user = the 'Master username' shown in the RDS console, not [{login}])");
    }

    Console.WriteLine($"  OK: [{login}] is db_owner of [{dbName}].");
}

Console.WriteLine("==> Running migrations...");
var options = new DbContextOptionsBuilder<AdPilotDbContext>()
    .UseSqlServer(dbConnStr)
    .Options;
await using (var db = new AdPilotDbContext(options, new TenantScope()))
{
    var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
    Console.WriteLine(pending.Count == 0
        ? "  No pending migrations."
        : $"  Applying {pending.Count} migration(s): {string.Join(", ", pending)}");
    await db.Database.MigrateAsync();
}

// Clear any previous seed so a re-run always produces the current code's data.
// TRUNCATE for the leaf tables (instant, minimal log) and DELETE for the five
// tables a foreign key points at, children first. RLS is never switched off:
// TRUNCATE is unaffected by a block predicate and DELETE only ever runs on the
// few parent rows left. A single large DELETE over the event tables was what
// timed out on the small RDS instance.
Console.WriteLine("==> Clearing previous data...");
await using (var conn = new SqlConnection(dbConnStr))
{
    await conn.OpenAsync();
    var truncateTables = new[]
    {
        "AttributionCredits", "AdEvents", "SpendEntries", "DailyCampaignStats",
        "FailedEvents", "AuditLogs", "RefreshTokens", "ApiKeys",
    };
    var deleteTables = new[] { "AttributionRuns", "Campaigns", "Users", "Advertisers", "Tenants" };

    foreach (var table in truncateTables)
    {
        await using var truncate = conn.CreateCommand();
        truncate.CommandTimeout = 120;
        truncate.CommandText = $"TRUNCATE TABLE dbo.[{table}];";
        await truncate.ExecuteNonQueryAsync();
        Console.WriteLine($"  truncated {table}");
    }

    foreach (var table in deleteTables)
    {
        await using var delete = conn.CreateCommand();
        delete.CommandTimeout = 120;
        delete.CommandText = $"DELETE FROM dbo.[{table}];";
        await delete.ExecuteNonQueryAsync();
        Console.WriteLine($"  cleared {table}");
    }

    // Defensive: an interrupted earlier run may have left the tenant policies
    // disabled; turn them back on so RLS is enforced before any new data lands.
    await using var policies = conn.CreateCommand();
    policies.CommandTimeout = 120;
    policies.CommandText = """
        DECLARE @on nvarchar(max) = N'';
        SELECT @on = @on + N'ALTER SECURITY POLICY ' + QUOTENAME(SCHEMA_NAME(schema_id)) + N'.'
                  + QUOTENAME(name) + N' WITH (STATE = ON);'
        FROM sys.security_policies WHERE is_enabled = 0;
        IF @on <> N'' EXEC sp_executesql @on;
        """;
    await policies.ExecuteNonQueryAsync();
}
Console.WriteLine("  Cleared.");

Console.WriteLine("==> Seeding 90 days of demo data...");
var seeder = new DemoSeeder(dbConnStr, new SystemClock());
var result = await seeder.SeedAsync(CancellationToken.None);
Console.WriteLine("  " + result.Summary);

Console.WriteLine();
Console.WriteLine($"==> Done. Set this in Vercel (ConnectionStrings__Default), then redeploy:");
Console.WriteLine($"    Server=tcp:{master.DataSource},1433;Database={dbName};User ID={(string.IsNullOrEmpty(master.UserID) ? "adpilot_admin" : master.UserID)};Password=<your password>;Encrypt=True;TrustServerCertificate=True;Connect Timeout=60;");
