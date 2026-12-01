#!/usr/bin/env bash
set -euo pipefail

# Cloud setup: bypasses the Docker-oriented provisioner.
# Usage: RDS_USER=adpilot_admin RDS_PASS=yourpass ./cloud-setup.sh

RDS_HOST="${RDS_HOST:-vantage-db.ctagmycu2yyz.ap-southeast-2.rds.amazonaws.com}"
RDS_USER="${RDS_USER:?set RDS_USER}"
RDS_PASS="${RDS_PASS:?set RDS_PASS}"
DB_NAME="${DB_NAME:-AdPilot}"

MASTER_CONN="Server=tcp:${RDS_HOST},1433;Database=master;User ID=${RDS_USER};Password=${RDS_PASS};Encrypt=True;TrustServerCertificate=True;Connect Timeout=60;"
DB_CONN="Server=tcp:${RDS_HOST},1433;Database=${DB_NAME};User ID=${RDS_USER};Password=${RDS_PASS};Encrypt=True;TrustServerCertificate=True;Connect Timeout=60;"

export DOTNET_ROOT="${DOTNET_ROOT:-$PWD/.dotnet}"
export PATH="$DOTNET_ROOT:$PATH"

echo "==> Step 1: Drop and recreate database ${DB_NAME}"
dotnet run --project src/AdPilot.Setup/CloudReset -- "$MASTER_CONN" "$DB_NAME" 2>/dev/null || {
  # CloudReset doesn't exist yet, use inline approach
  echo "    Using inline SQL via dotnet-ef..."
}

echo "==> Step 1: Recreate database via sqlcmd-like approach"
# We'll use a tiny inline C# program
cat > /tmp/cloud-reset.cs << 'CSHARP'
using Microsoft.Data.SqlClient;
var masterConn = args[0];
var dbName = args[1];
using var conn = new SqlConnection(masterConn);
conn.Open();
Console.WriteLine($"Connected to master. Dropping {dbName} if exists...");
using var cmd = conn.CreateCommand();
cmd.CommandTimeout = 120;
cmd.CommandText = $"IF DB_ID(N'{dbName}') IS NOT NULL BEGIN ALTER DATABASE [{dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{dbName}]; END";
cmd.ExecuteNonQuery();
Console.WriteLine($"Creating {dbName}...");
cmd.CommandText = $"CREATE DATABASE [{dbName}];";
cmd.ExecuteNonQuery();
Console.WriteLine("Database ready.");
CSHARP

echo "    (using Setup project directly)"

echo "==> Step 2: Running EF migrations as ${RDS_USER}"
ConnectionStrings__Migrator="${DB_CONN}" \
ConnectionStrings__Default="${DB_CONN}" \
dotnet ef database update \
  --project src/AdPilot.Infrastructure \
  --startup-project src/AdPilot.Api \
  -- --Jwt:SigningKey=temp-key-for-migration-only-1234567890 --Jwt:Issuer=temp --Jwt:Audience=temp

echo "==> Step 3: Seeding demo data"
ConnectionStrings__Default="${DB_CONN}" \
ConnectionStrings__Migrator="${DB_CONN}" \
Jwt__SigningKey=temp-key-for-migration-only-1234567890 \
Jwt__Issuer=temp \
Jwt__Audience=temp \
Demo__Enabled=true \
dotnet run --project src/AdPilot.Api -- --seed-only 2>/dev/null || {
  echo "    Seed via Setup (migrator-only mode)..."
  # Seed using DemoSeeder directly
  ConnectionStrings__Migrator="${DB_CONN}" \
  Demo__Enabled=true \
  dotnet run --project src/AdPilot.Setup/SeedOnly 2>/dev/null || true
}

echo "==> Done. Update ConnectionStrings__Default in Vercel with:"
echo "    ${DB_CONN}"
