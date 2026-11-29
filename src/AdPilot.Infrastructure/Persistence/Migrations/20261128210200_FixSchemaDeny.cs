using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdPilot.Infrastructure.Persistence.Migrations;

/// <summary>
/// Repairs databases that ran the first version of the grants migration. A
/// schema-scoped DENY of CONTROL also denies SELECT on every object in the
/// schema and overrides the object-level GRANTs, so the runtime login could not
/// read anything. Removing the DENY restores those GRANTs.
/// </summary>
[DbContext(typeof(AdPilotDbContext))]
[Migration("20261128210200_FixSchemaDeny")]
public partial class FixSchemaDeny : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF DATABASE_PRINCIPAL_ID(N'adpilot_app') IS NOT NULL
                REVOKE ALTER, CONTROL ON SCHEMA::dbo TO [adpilot_app];
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF DATABASE_PRINCIPAL_ID(N'adpilot_app') IS NOT NULL
                DENY ALTER, CONTROL ON SCHEMA::dbo TO [adpilot_app];
            """);
    }
}
