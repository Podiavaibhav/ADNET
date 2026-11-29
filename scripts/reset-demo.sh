#!/usr/bin/env bash
# Wipes the demo database volume and rebuilds everything from scratch, so the setup
# container re-seeds all demo data (users, campaigns, events, spend, attribution).
# The seeder skips when tenants already exist, so use this if the DB was restarted
# mid-seed and shows users but no campaigns.
set -euo pipefail
cd "$(dirname "$0")/.."
[ -f .env ] || ./scripts/setup-env.sh
docker compose down -v
docker compose up --build -d
echo "Waiting for the API..."
for _ in $(seq 1 60); do
  if curl -fsS http://127.0.0.1:${ADPILOT_HTTP_PORT:-8080}/health/ready >/dev/null 2>&1; then
    echo "Ready: http://127.0.0.1:${ADPILOT_HTTP_PORT:-8080}"; exit 0
  fi
  sleep 3
done
echo "API did not become ready in time; run: docker compose logs api setup" >&2; exit 1
