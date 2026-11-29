using AdPilot.Application.Abstractions;
using AdPilot.Infrastructure.Persistence;
using AdPilot.Infrastructure.Setup;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

// One-time, idempotent setup:
//   1. create the database and the two logins (bootstrap login only),
//   2. apply EF Core migrations as the migrator login,
//   3. seed deterministic demo data when DEMO is enabled.
// Running it again changes nothing.

string Require(string name) =>
    Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
        ? value
        : throw new InvalidOperationException($"Environment variable {name} is required.");

var bootstrap = Require("ConnectionStrings__Bootstrap");
var migrator = Require("ConnectionStrings__Migrator");
var app = Require("ConnectionStrings__Default");
var appUser = Environment.GetEnvironmentVariable("APP_DB_USER") ?? "adpilot_app";
var appPassword = Require("APP_DB_PASSWORD");
var migratorUser = Environment.GetEnvironmentVariable("MIGRATOR_DB_USER") ?? "adpilot_migrator";
var migratorPassword = Require("MIGRATOR_DB_PASSWORD");
var demoEnabled = string.Equals(
    Environment.GetEnvironmentVariable("Demo__Enabled") ?? "true", "true", StringComparison.OrdinalIgnoreCase);

Console.WriteLine("AdPilot setup: database and logins.");
var provisioner = new DatabaseProvisioner();
await provisioner.ProvisionAsync(new DatabaseProvisioner.Options(
    bootstrap, migrator, app, migratorUser, migratorPassword, appUser, appPassword));

var target = new SqlConnectionStringBuilder(migrator);
Console.WriteLine($"AdPilot setup: migrating database '{target.InitialCatalog}' as {target.UserID}.");

var options = new DbContextOptionsBuilder<AdPilotDbContext>()
    .UseSqlServer(migrator)
    .Options;
await using (var db = new AdPilotDbContext(options, new TenantScope()))
{
    var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
    Console.WriteLine(pending.Count == 0
        ? "AdPilot setup: no pending migrations."
        : $"AdPilot setup: applying {pending.Count} migration(s): {string.Join(", ", pending)}.");
    await db.Database.MigrateAsync();
}

if (demoEnabled)
{
    var seeder = new DemoSeeder(migrator, new SystemClock());
    var result = await seeder.SeedAsync(CancellationToken.None);
    Console.WriteLine("AdPilot setup: " + result.Summary);
}
else
{
    Console.WriteLine("AdPilot setup: demo seeding disabled.");
}

Console.WriteLine("AdPilot setup: done.");
