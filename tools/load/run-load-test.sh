#!/usr/bin/env bash
set -euo pipefail

# AdPilot k6 Load Test Wrapper (W13)
#
# Creates a test API key, runs the k6 load test, then reconciles the database.
#
# Prerequisites:
#   - Docker Compose stack running
#   - k6 installed (brew install k6)
#   - .env sourced

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_DIR="$(cd "$SCRIPT_DIR/../.." && pwd)"
EVIDENCE_DIR="$PROJECT_DIR/docs/evidence"

# Load .env
if [[ -f "$PROJECT_DIR/.env" ]]; then
    set -a
    # shellcheck disable=SC1091
    source "$PROJECT_DIR/.env"
    set +a
fi

SA_PASSWORD="${MSSQL_SA_PASSWORD:?Set MSSQL_SA_PASSWORD}"
APP_PASSWORD="${APP_DB_PASSWORD:?Set APP_DB_PASSWORD}"
APP_USER="${APP_DB_USER:-adpilot_app}"
API_URL="${API_URL:-http://localhost:8080}"
TOTAL_EVENTS="${LOAD_TEST_EVENTS:-100000}"
BATCH_SIZE="${LOAD_TEST_BATCH_SIZE:-500}"

DOCKER_HOST_VAR="${DOCKER_HOST:-unix:///var/run/docker.sock}"
DOCKER_CONFIG_VAR="${DOCKER_CONFIG:-$PROJECT_DIR/.docker}"
export DOCKER_HOST="$DOCKER_HOST_VAR"
export DOCKER_CONFIG="$DOCKER_CONFIG_VAR"

sqlcmd_sa() {
    docker compose -f "$PROJECT_DIR/compose.yaml" exec -T db \
        /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$SA_PASSWORD" -d AdPilot "$@"
}

echo "=== AdPilot Load Test ==="
echo "Target: $TOTAL_EVENTS events in batches of $BATCH_SIZE"
echo ""

# Check k6
if ! command -v k6 &> /dev/null; then
    echo "ERROR: k6 not found. Install with: brew install k6"
    exit 1
fi

# Check stack is running
echo "--- Checking stack health ---"
HTTP_CODE=$(curl -s -o /dev/null -w "%{http_code}" "$API_URL/health/ready" || echo "000")
if [[ "$HTTP_CODE" != "200" ]]; then
    echo "ERROR: API not healthy (HTTP $HTTP_CODE). Start the stack first."
    exit 1
fi
echo "API healthy."

# Step 1: Login as admin and create a test API key
echo ""
echo "--- Step 1: Creating test API key ---"
LOGIN_RESP=$(curl -s -X POST "$API_URL/api/v1/auth/login" \
    -H "Content-Type: application/json" \
    -d '{"email":"admin@alpha.test","password":"Demo_Passw0rd!2026"}')

TOKEN=$(echo "$LOGIN_RESP" | python3 -c "import sys,json; print(json.load(sys.stdin).get('accessToken',''))" 2>/dev/null)
if [[ -z "$TOKEN" ]]; then
    echo "ERROR: Failed to login. Response: $LOGIN_RESP"
    exit 1
fi

API_KEY_RESP=$(curl -s -X POST "$API_URL/api/v1/api-keys" \
    -H "Authorization: Bearer $TOKEN" \
    -H "Content-Type: application/json")
API_KEY=$(echo "$API_KEY_RESP" | python3 -c "import sys,json; print(json.load(sys.stdin).get('rawKey',''))" 2>/dev/null)

if [[ -z "$API_KEY" ]]; then
    echo "ERROR: Failed to create API key. Response: $API_KEY_RESP"
    exit 1
fi
echo "API key created: ${API_KEY:0:12}..."

# Step 2: Get advertiser and campaign IDs for the test tenant
echo ""
echo "--- Step 2: Getting advertiser and campaign IDs ---"
ADVERTISERS_RESP=$(curl -s "$API_URL/api/v1/advertisers" -H "Authorization: Bearer $TOKEN")
ADVERTISER_ID=$(echo "$ADVERTISERS_RESP" | python3 -c "import sys,json; d=json.load(sys.stdin); print(d[0]['id'] if isinstance(d,list) and d else d.get('items',[{}])[0].get('id',''))" 2>/dev/null)

CAMPAIGNS_RESP=$(curl -s "$API_URL/api/v1/campaigns?advertiserId=$ADVERTISER_ID&status=Active&pageSize=5" -H "Authorization: Bearer $TOKEN")
CAMPAIGN_IDS=$(echo "$CAMPAIGNS_RESP" | python3 -c "
import sys,json
d=json.load(sys.stdin)
items = d.get('items', d) if isinstance(d, dict) else d
ids = [c['id'] for c in items[:5] if c.get('status') == 'Active']
print(','.join(ids))
" 2>/dev/null)

echo "Advertiser: $ADVERTISER_ID"
echo "Campaigns: $CAMPAIGN_IDS"

# Step 3: Raise rate limits for the test
echo ""
echo "--- Step 3: Noting pre-test event count ---"
PRE_COUNT=$(sqlcmd_sa -Q "SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.AdEvents;" -h -1 -W | tr -d '[:space:]')
echo "Pre-test event count: $PRE_COUNT"

# Step 4: Run k6
echo ""
echo "--- Step 4: Running k6 load test ---"
START_TIME=$(date +%s)

k6 run \
    --env "API_URL=$API_URL" \
    --env "API_KEY=$API_KEY" \
    --env "TOTAL_EVENTS=$TOTAL_EVENTS" \
    --env "BATCH_SIZE=$BATCH_SIZE" \
    --env "ADVERTISER_ID=$ADVERTISER_ID" \
    --env "CAMPAIGN_IDS=$CAMPAIGN_IDS" \
    "$SCRIPT_DIR/k6-load-test.js" 2>&1 | tee "$SCRIPT_DIR/k6-output.log"

END_TIME=$(date +%s)
DURATION=$((END_TIME - START_TIME))

# Step 5: Wait for worker to drain the queue
echo ""
echo "--- Step 5: Waiting for queue to drain ---"
sleep 10

# Poll until queue is empty or timeout
DRAIN_TIMEOUT=300
DRAIN_START=$(date +%s)
while true; do
    QUEUE_DEPTH=$(docker compose -f "$PROJECT_DIR/compose.yaml" exec -T rabbitmq \
        rabbitmqctl list_queues name messages --formatter json 2>/dev/null | \
        python3 -c "
import sys,json
try:
    qs = json.load(sys.stdin)
    total = sum(q.get('messages', 0) for q in qs if 'adpilot' in q.get('name',''))
    print(total)
except: print(-1)
" 2>/dev/null || echo "-1")

    if [[ "$QUEUE_DEPTH" == "0" ]]; then
        echo "Queue drained."
        break
    fi

    ELAPSED=$(($(date +%s) - DRAIN_START))
    if [[ "$ELAPSED" -gt "$DRAIN_TIMEOUT" ]]; then
        echo "WARNING: Queue not drained after ${DRAIN_TIMEOUT}s (depth: $QUEUE_DEPTH)"
        break
    fi

    echo "  Queue depth: $QUEUE_DEPTH, waiting..."
    sleep 5
done

# Step 6: Reconcile
echo ""
echo "--- Step 6: Database reconciliation ---"
POST_COUNT=$(sqlcmd_sa -Q "SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.AdEvents;" -h -1 -W | tr -d '[:space:]')
NEW_EVENTS=$((POST_COUNT - PRE_COUNT))
FAILED_COUNT=$(sqlcmd_sa -Q "SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.FailedEvents WHERE Status = 'Pending';" -h -1 -W | tr -d '[:space:]')

echo "Pre-test events:  $PRE_COUNT"
echo "Post-test events: $POST_COUNT"
echo "New events:       $NEW_EVENTS"
echo "Failed events:    $FAILED_COUNT"
echo "Duration:         ${DURATION}s"

# Check DailyCampaignStats consistency
STATS_SUM=$(sqlcmd_sa -Q "SET NOCOUNT ON; SELECT SUM(Impressions) + SUM(Clicks) FROM dbo.DailyCampaignStats;" -h -1 -W | tr -d '[:space:]')
EVENT_SUM=$(sqlcmd_sa -Q "SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.AdEvents WHERE Type IN ('Impression', 'Click');" -h -1 -W | tr -d '[:space:]')

echo "DailyCampaignStats total (imp+clk): $STATS_SUM"
echo "AdEvents impression+click count:    $EVENT_SUM"

# Step 7: Save results
mkdir -p "$EVIDENCE_DIR"
RESULTS_FILE="$EVIDENCE_DIR/w13-load-test.md"

HW_CPU=$(sysctl -n machdep.cpu.brand_string 2>/dev/null || echo "unknown")
HW_MEM=$(sysctl -n hw.memsize 2>/dev/null | awk '{printf "%.0f GB", $1/1073741824}' || echo "unknown")

# Read k6 results if available
K6_RESULTS=""
if [[ -f "$SCRIPT_DIR/k6-results.json" ]]; then
    K6_RESULTS=$(cat "$SCRIPT_DIR/k6-results.json")
fi

cat > "$RESULTS_FILE" << EOF
# W13 — Load Test Evidence

## Environment

| Item | Value |
| --- | --- |
| CPU | $HW_CPU |
| Memory | $HW_MEM |
| SQL Server | 2022 Developer (amd64 under Rosetta emulation) |
| Container | Colima VM (vz-rosetta) |
| API | AdPilot .NET 10 behind Nginx |
| Worker | Single instance, manual ack |
| RabbitMQ | 4.2 management-alpine |

## Test Parameters

| Parameter | Value |
| --- | --- |
| Total events | $TOTAL_EVENTS |
| Batch size | $BATCH_SIZE |
| Concurrency (VUs) | 10 |
| Duplicate ratio | 10% |

## Results

| Metric | Value |
| --- | --- |
| Duration | ${DURATION}s |
| Pre-test events | $PRE_COUNT |
| Post-test events | $POST_COUNT |
| New unique events | $NEW_EVENTS |
| Failed events (pending) | $FAILED_COUNT |
| DailyCampaignStats sum | $STATS_SUM |
| AdEvents imp+click count | $EVENT_SUM |
| Stats match | $([ "$STATS_SUM" = "$EVENT_SUM" ] && echo "YES" || echo "NO — investigate") |

## k6 Output

\`\`\`json
$K6_RESULTS
\`\`\`

## Reconciliation

Every unique valid event should appear exactly once in AdEvents.
DailyCampaignStats totals (impressions + clicks) should match the
count of impression and click events in AdEvents.

$([ "$STATS_SUM" = "$EVENT_SUM" ] && echo "**PASS**: Stats reconcile with events." || echo "**CHECK**: Stats and events differ — may indicate in-flight processing or race condition.")

## Reproduction

\`\`\`bash
./tools/load/run-load-test.sh
\`\`\`

Rate limits were not modified for this run. For higher throughput testing,
increase ingestion rate limits in the API configuration.

**Note:** Results are from emulated SQL Server on Apple Silicon.
EOF

echo ""
echo "=== Load test complete ==="
echo "Results saved to: $RESULTS_FILE"
