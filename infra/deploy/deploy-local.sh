#!/usr/bin/env bash
set -euo pipefail

# Local deployment script for AdPilot.
# Usage: ./infra/deploy/deploy-local.sh [image-tag]
# Defaults to building from source if no tag is given.

REPO_ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$REPO_ROOT"

TAG="${1:-local}"
COMPOSE="docker compose"
HEALTH_URL="http://localhost:${ADPILOT_HTTP_PORT:-8080}/health/ready"
MAX_WAIT=120
PREVIOUS_TAG_FILE="$REPO_ROOT/infra/deploy/.previous-tag"

source .env 2>/dev/null || true

log() { echo "[deploy] $(date +%H:%M:%S) $*"; }

check_health() {
    local attempts=0
    local interval=5
    local max_attempts=$((MAX_WAIT / interval))
    while [ $attempts -lt $max_attempts ]; do
        if curl -fsS "$HEALTH_URL" -o /dev/null 2>/dev/null; then
            return 0
        fi
        attempts=$((attempts + 1))
        sleep $interval
    done
    return 1
}

# --- Step 1: Back up the database ---
log "Backing up database..."
BACKUP_DIR="$REPO_ROOT/infra/deploy/backups"
mkdir -p "$BACKUP_DIR"
BACKUP_FILE="$BACKUP_DIR/adpilot-$(date +%Y%m%d-%H%M%S).bak"

$COMPOSE exec -T db /opt/mssql-tools18/bin/sqlcmd -C \
    -S localhost -U sa -P "$MSSQL_SA_PASSWORD" \
    -Q "BACKUP DATABASE [AdPilot] TO DISK = N'/var/opt/mssql/backup.bak' WITH INIT, COMPRESSION" \
    -b 2>/dev/null && \
    docker cp "$($COMPOSE ps -q db)":/var/opt/mssql/backup.bak "$BACKUP_FILE" 2>/dev/null && \
    log "Database backed up to $BACKUP_FILE" || \
    log "WARNING: Database backup failed (may be first run). Continuing..."

# --- Step 2: Save current tag for rollback ---
if [ -f "$PREVIOUS_TAG_FILE" ]; then
    cp "$PREVIOUS_TAG_FILE" "${PREVIOUS_TAG_FILE}.old"
fi
echo "$TAG" > "$PREVIOUS_TAG_FILE"

# --- Step 3: Build / pull images ---
log "Building with tag: $TAG"
$COMPOSE build 2>&1 | tail -5

# --- Step 4: Run migrations via setup container ---
log "Running migrations..."
$COMPOSE up setup --wait 2>&1 | tail -5
log "Migrations complete."

# --- Step 5: Deploy all services ---
log "Starting services..."
$COMPOSE up -d 2>&1 | tail -10

# --- Step 6: Health check ---
log "Waiting for health check at $HEALTH_URL (max ${MAX_WAIT}s)..."
if check_health; then
    log "SUCCESS: Deployment healthy. Tag: $TAG"
    exit 0
else
    log "FAILURE: Health check failed after ${MAX_WAIT}s."

    # --- Step 7: Rollback on failure ---
    if [ -f "${PREVIOUS_TAG_FILE}.old" ]; then
        ROLLBACK_TAG=$(cat "${PREVIOUS_TAG_FILE}.old")
        log "Rolling back to previous tag: $ROLLBACK_TAG"
        exec "$REPO_ROOT/infra/deploy/rollback-local.sh" "$ROLLBACK_TAG"
    else
        log "No previous tag available for rollback."
        exit 1
    fi
fi
