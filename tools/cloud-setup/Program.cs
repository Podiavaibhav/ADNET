using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using AdPilot.Infrastructure.Persistence;
using AdPilot.Infrastructure.Setup;
using AdPilot.Application.Abstractions;

var connStr = Environment.GetEnvironmentVariable("CONNECTION_STRING")
    ?? throw new Exception("Set CONNECTION_STRING env var");

// Step 1: Ensure database exists (skip if already there)
var csb = new SqlConnectionStringBuilder(connStr);
var dbName = csb.InitialCatalog;
csb.InitialCatalog = "master";

Console.WriteLine($"Connecting to master on {csb.DataSource}...");
await using (var master = new SqlConnection(csb.ConnectionString))
{
    await master.OpenAsync();
    Console.WriteLine("Connected to master.");

    await using var cmd = master.CreateCommand();
    cmd.CommandTimeout = 120;
    cmd.CommandText = $"IF DB_ID(N'{dbName}') IS NULL CREATE DATABASE [{dbName}];";
    await cmd.ExecuteNonQueryAsync();
    Console.WriteLine($"Database '{dbName}' ready.");
}

// Step 2: Run EF Core migrations
Console.WriteLine("Running migrations...");
var options = new DbContextOptionsBuilder<AdPilotDbContext>()
    .UseSqlServer(connStr)
    .Options;
await using (var db = new AdPilotDbContext(options, new TenantScope()))
{
    await db.Database.MigrateAsync();
}
Console.WriteLine("Migrations complete.");

// Step 2.5: Clear existing partial data so seeder can run fresh
Console.WriteLine("Clearing partial data for re-seed...");
await using (var cleanConn = new SqlConnection(connStr))
{
    await cleanConn.OpenAsync();
    var cleanCmd = cleanConn.CreateCommand();
    cleanCmd.CommandTimeout = 120;
    cleanCmd.CommandText = @"
        DELETE FROM dbo.AttributionCredits;
        DELETE FROM dbo.AdEvents;
        DELETE FROM dbo.SpendEntries;
        DELETE FROM dbo.DailyCampaignStats;
        DELETE FROM dbo.FailedEvents;
        DELETE FROM dbo.AttributionRuns;
        DELETE FROM dbo.AuditLogs;
        DELETE FROM dbo.RefreshTokens;
        DELETE FROM dbo.ApiKeys;
        DELETE FROM dbo.Campaigns;
        DELETE FROM dbo.Users;
        DELETE FROM dbo.Advertisers;
        DELETE FROM dbo.Tenants;";
    await cleanCmd.ExecuteNonQueryAsync();
}
Console.WriteLine("Tables cleared.");

// Step 3: Seed demo data
Console.WriteLine("Seeding demo data...");
var seeder = new DemoSeeder(connStr, new SystemClock());
var result = await seeder.SeedAsync(CancellationToken.None);
Console.WriteLine("Seed: " + result.Summary);

Console.WriteLine("\nAll done! Your database is ready.");
