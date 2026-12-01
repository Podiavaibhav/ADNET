#!/usr/bin/env bash
# Recreates (creates if missing) the cloud database, migrates and re-seeds it.
#
# On RDS for SQL Server the given login is db_owner only of databases it created
# itself, so this script never drops or alters an existing database (that fails
# with error 5011). A database owned by somebody else must be granted first:
#   ALTER ROLE db_owner ADD MEMBER [<login>];   -- run as the RDS master user
#
# Usage:
#   RDS_USER=adpilot_admin RDS_PASS='...' bash scripts/cloud-reseed.sh
#   RDS_USER=adpilot_admin RDS_PASS='...' DB_NAME=AdPilotLive bash scripts/cloud-reseed.sh
set -euo pipefail
cd "$(dirname "$0")/.."

export DOTNET_ROOT="${DOTNET_ROOT:-$PWD/.dotnet}"
export PATH="$DOTNET_ROOT:$PATH"

RDS_HOST="${RDS_HOST:-vantage-db.ctagmycu2yyz.ap-southeast-2.rds.amazonaws.com}"
RDS_USER="${RDS_USER:?set RDS_USER}"
RDS_PASS="${RDS_PASS:?set RDS_PASS}"
# Default to a name this login can own. The pre-existing AdPilot/Vantage
# databases belong to the RDS internal owner and are not writable by it.
DB_NAME="${DB_NAME:-AdPilotLive}"

DB_CONN="Server=tcp:${RDS_HOST},1433;Database=${DB_NAME};User ID=${RDS_USER};Password=${RDS_PASS};Encrypt=True;TrustServerCertificate=True;Connect Timeout=60;"
MASTER_CONN="Server=tcp:${RDS_HOST},1433;Database=master;User ID=${RDS_USER};Password=${RDS_PASS};Encrypt=True;TrustServerCertificate=True;Connect Timeout=60;"

echo "==> Migrating and seeding ${DB_NAME} on ${RDS_HOST} as ${RDS_USER}..."
DB_CONN="$DB_CONN" MASTER_CONN="$MASTER_CONN" DB_NAME="$DB_NAME" dotnet run --project tools/reseed
