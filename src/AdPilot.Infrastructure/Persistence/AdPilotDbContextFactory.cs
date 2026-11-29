using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AdPilot.Infrastructure.Persistence;

/// <summary>
/// Design-time only: used by `dotnet ef` to build the model. It never opens a
/// connection when adding or scripting a migration.
/// </summary>
public sealed class AdPilotDbContextFactory : IDesignTimeDbContextFactory<AdPilotDbContext>
{
    public AdPilotDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Migrator")
            ?? "Server=127.0.0.1,1433;Database=AdPilot;User Id=adpilot_migrator;Password=design-time-only;TrustServerCertificate=True;Encrypt=False";

        var options = new DbContextOptionsBuilder<AdPilotDbContext>()
            .UseSqlServer(connection)
            .Options;

        return new AdPilotDbContext(options, new TenantScope());
    }
}
