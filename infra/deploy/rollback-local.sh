#!/usr/bin/env bash
set -euo pipefail

# Rollback script for AdPilot local deployment.
# Usage: ./infra/deploy/rollback-local.sh [previous-tag]

REPO_ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$REPO_ROOT"

PREVIOUS_TAG="${1:-}"
COMPOSE="docker compose"
HEALTH_URL="http://localhost:${ADPILOT_HTTP_PORT:-8080}/health/ready"
MAX_WAIT=120

source .env 2>/dev/null || true

log() { echo "[rollback] $(date +%H:%M:%S) $*"; }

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

if [ -z "$PREVIOUS_TAG" ]; then
    PREVIOUS_TAG_FILE="$REPO_ROOT/infra/deploy/.previous-tag.old"
    if [ -f "$PREVIOUS_TAG_FILE" ]; then
        PREVIOUS_TAG=$(cat "$PREVIOUS_TAG_FILE")
    else
        log "ERROR: No previous tag specified and no .previous-tag.old file found."
        log "Usage: $0 <previous-tag>"
        exit 1
    fi
fi

log "Rolling back to tag: $PREVIOUS_TAG"

# --- Step 1: Stop current containers ---
log "Stopping current containers..."
$COMPOSE down --timeout 30 2>&1 | tail -5

# --- Step 2: Rebuild with previous tag ---
log "Rebuilding with previous tag..."
$COMPOSE build 2>&1 | tail -5

# --- Step 3: Start services ---
log "Starting services with rolled-back images..."
$COMPOSE up -d 2>&1 | tail -10

# --- Step 4: Health check ---
log "Waiting for health check at $HEALTH_URL (max ${MAX_WAIT}s)..."
if check_health; then
    log "SUCCESS: Rollback healthy. Tag: $PREVIOUS_TAG"
    echo "$PREVIOUS_TAG" > "$REPO_ROOT/infra/deploy/.previous-tag"
    exit 0
else
    log "FAILURE: Rollback health check also failed. Manual intervention required."
    log "Check: $COMPOSE logs api"
    exit 1
fi
