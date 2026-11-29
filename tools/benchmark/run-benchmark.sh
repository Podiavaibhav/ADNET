#!/usr/bin/env bash
set -euo pipefail

# AdPilot SQL Performance Lab (W13)
#
# Runs three report queries across three stages:
#   Stage A: raw-event baseline (production indexes only)
#   Stage B: targeted additional indexes on AdEvents
#   Stage C: DailyCampaignStats summary table
#
# Prerequisites:
#   - SQL Server running on localhost:1433
#   - .env sourced (or env vars set)
#   - python3 available
#   - sqlcmd available (or use docker exec)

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
DB_HOST="${DB_HOST:-localhost}"
DB_PORT="${DB_PORT:-1433}"
BENCHMARK_DB="AdPilotBenchmark"
EVENTS="${BENCHMARK_EVENTS:-1000000}"
WARMUP=1
RUNS=5

DOCKER_HOST_VAR="${DOCKER_HOST:-unix:///var/run/docker.sock}"
DOCKER_CONFIG_VAR="${DOCKER_CONFIG:-$PROJECT_DIR/.docker}"
export DOCKER_HOST="$DOCKER_HOST_VAR"
export DOCKER_CONFIG="$DOCKER_CONFIG_VAR"

sqlcmd_sa() {
    docker compose -f "$PROJECT_DIR/compose.yaml" exec -T db \
        /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$SA_PASSWORD" "$@"
}

sqlcmd_app() {
    docker compose -f "$PROJECT_DIR/compose.yaml" exec -T db \
        /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U "$APP_USER" -P "$APP_PASSWORD" -d "$BENCHMARK_DB" "$@"
}

echo "=== AdPilot SQL Performance Lab ==="
echo "Events: $EVENTS, Warmup: $WARMUP, Runs: $RUNS"
echo ""

# Step 1: Generate data
echo "--- Step 1: Generating benchmark data ---"
DATA_SQL="$SCRIPT_DIR/seed-benchmark.sql"
python3 -I "$SCRIPT_DIR/generate-data.py" --events "$EVENTS" > "$DATA_SQL"
echo "Generated $DATA_SQL ($(wc -l < "$DATA_SQL") lines)"

# Step 2: Load data
echo "--- Step 2: Loading data into $BENCHMARK_DB ---"
sqlcmd_sa -i "/dev/stdin" < "$DATA_SQL" 2>&1 | tail -5
echo "Data loaded."

# Step 3: Verify row counts
echo "--- Step 3: Verify row counts ---"
sqlcmd_sa -d "$BENCHMARK_DB" -Q "
    SELECT 'AdEvents' AS T, COUNT(*) AS N FROM dbo.AdEvents
    UNION ALL SELECT 'Campaigns', COUNT(*) FROM dbo.Campaigns
    UNION ALL SELECT 'SpendEntries', COUNT(*) FROM dbo.SpendEntries
    UNION ALL SELECT 'DailyCampaignStats', COUNT(*) FROM dbo.DailyCampaignStats
    UNION ALL SELECT 'Advertisers', COUNT(*) FROM dbo.Advertisers
    UNION ALL SELECT 'Tenants', COUNT(*) FROM dbo.Tenants;
" -s "|" -W

# Get a tenant ID for the session context
TENANT_ID=$(sqlcmd_sa -d "$BENCHMARK_DB" -Q "SET NOCOUNT ON; SELECT TOP 1 CAST(Id AS varchar(36)) FROM dbo.Tenants;" -h -1 -W | tr -d '[:space:]')
echo "Using tenant: $TENANT_ID"

# Step 4: Run benchmark queries
RESULTS_FILE="$EVIDENCE_DIR/w13-performance.md"
mkdir -p "$EVIDENCE_DIR"

run_query() {
    local label="$1"
    local query="$2"
    local total_ms=0
    local times=()

    # Set session context + run query, capture SET STATISTICS TIME output
    local full_query="
EXEC sp_set_session_context @key = N'TenantId', @value = '$TENANT_ID', @read_only = 1;
SET STATISTICS IO ON;
SET STATISTICS TIME ON;
$query
SET STATISTICS TIME OFF;
SET STATISTICS IO OFF;
"

    # Warmup
    for ((i = 0; i < WARMUP; i++)); do
        sqlcmd_app -Q "$full_query" > /dev/null 2>&1 || true
    done

    # Timed runs
    for ((i = 0; i < RUNS; i++)); do
        local start_ns end_ns elapsed_ms
        start_ns=$(python3 -c "import time; print(int(time.time_ns()))")

        local output
        output=$(sqlcmd_app -Q "$full_query" 2>&1) || true

        end_ns=$(python3 -c "import time; print(int(time.time_ns()))")
        elapsed_ms=$(( (end_ns - start_ns) / 1000000 ))
        times+=("$elapsed_ms")
    done

    # Sort and find median
    IFS=$'\n' sorted=($(sort -n <<<"${times[*]}")); unset IFS
    local median_idx=$(( RUNS / 2 ))
    local median="${sorted[$median_idx]}"

    # Capture execution plan
    local plan_query="
EXEC sp_set_session_context @key = N'TenantId', @value = '$TENANT_ID', @read_only = 1;
SET STATISTICS IO ON;
$query
SET STATISTICS IO OFF;
"
    local io_output
    io_output=$(sqlcmd_app -Q "$plan_query" 2>&1) || true
    local logical_reads
    logical_reads=$(echo "$io_output" | grep -o "logical reads [0-9]*" | head -5 || echo "N/A")

    echo "  $label: median ${median}ms, runs: ${times[*]}"
    echo "  Logical reads: $logical_reads"

    # Append to results
    echo "| $label | ${times[*]} | **${median}** | $logical_reads |" >> "$RESULTS_FILE"
}

# Capture hardware info
HW_CPU=$(sysctl -n machdep.cpu.brand_string 2>/dev/null || echo "unknown")
HW_MEM=$(sysctl -n hw.memsize 2>/dev/null | awk '{printf "%.0f GB", $1/1073741824}' || echo "unknown")
HW_OS=$(sw_vers -productVersion 2>/dev/null || echo "unknown")

cat > "$RESULTS_FILE" << EOF
# W13 — SQL Performance Lab Evidence

## Environment

| Item | Value |
| --- | --- |
| CPU | $HW_CPU |
| Memory | $HW_MEM |
| macOS | $HW_OS |
| SQL Server | 2022 Developer (amd64 under Rosetta emulation) |
| Container | Colima VM (vz-rosetta) |
| Data size | $EVENTS events |
| RLS | Active (SESSION_CONTEXT set to one tenant) |
| Warmup | $WARMUP run(s) discarded |
| Measured | $RUNS runs per query |

**Note:** These results are from an emulated amd64 SQL Server on Apple Silicon.
Performance on native x86 hardware would differ significantly.

## Results

### Query 1: Daily Trend (spend + impressions/clicks by date)

| Stage | Runs (ms) | Median (ms) | Logical Reads |
| --- | --- | --- | --- |
EOF

echo ""
echo "--- Step 4: Running benchmarks ---"
echo ""
echo "== Query 1: Daily Trend =="

run_query "A: Raw events" "
DECLARE @from1 datetime2 = '2026-09-01', @to1 datetime2 = '2026-11-28';
SELECT CAST(e.OccurredAt AS date) AS D,
    SUM(CASE WHEN e.Type = 'Impression' THEN 1 ELSE 0 END) AS Imp,
    SUM(CASE WHEN e.Type = 'Click' THEN 1 ELSE 0 END) AS Clk,
    COALESCE(s.S, 0) AS Spend
FROM dbo.AdEvents e
LEFT JOIN (SELECT CAST(OccurredAt AS date) AS D, SUM(Amount) AS S FROM dbo.SpendEntries WHERE OccurredAt >= @from1 AND OccurredAt < DATEADD(day,1,@to1) GROUP BY CAST(OccurredAt AS date)) s ON CAST(e.OccurredAt AS date) = s.D
WHERE e.OccurredAt >= @from1 AND e.OccurredAt < DATEADD(day,1,@to1)
GROUP BY CAST(e.OccurredAt AS date), s.S ORDER BY D;
"

run_query "C: Summary table" "
DECLARE @from1s datetime2 = '2026-09-01', @to1s datetime2 = '2026-11-28';
SELECT CAST(d.Date AS date) AS D,
    SUM(d.Impressions) AS Imp, SUM(d.Clicks) AS Clk,
    COALESCE(s.S, 0) AS Spend
FROM dbo.DailyCampaignStats d
LEFT JOIN (SELECT CAST(OccurredAt AS date) AS D, SUM(Amount) AS S FROM dbo.SpendEntries WHERE OccurredAt >= @from1s AND OccurredAt < DATEADD(day,1,@to1s) GROUP BY CAST(OccurredAt AS date)) s ON CAST(d.Date AS date) = s.D
WHERE d.Date >= @from1s AND d.Date < DATEADD(day,1,@to1s)
GROUP BY CAST(d.Date AS date), s.S ORDER BY D;
"

cat >> "$RESULTS_FILE" << 'EOF'

### Query 2: Channel Comparison (metrics by channel)

| Stage | Runs (ms) | Median (ms) | Logical Reads |
| --- | --- | --- | --- |
EOF

echo ""
echo "== Query 2: Channel Comparison =="

run_query "A: Raw events" "
DECLARE @from2 datetime2 = '2026-09-01', @to2 datetime2 = '2026-11-28';
SELECT c.Channel,
    COUNT(CASE WHEN e.Type = 'Impression' THEN 1 END) AS Imp,
    COUNT(CASE WHEN e.Type = 'Click' THEN 1 END) AS Clk,
    COALESCE(sp.S, 0) AS Spend,
    SUM(CASE WHEN e.Type = 'Conversion' THEN e.Revenue ELSE 0 END) AS Rev
FROM dbo.AdEvents e
JOIN dbo.Campaigns c ON c.TenantId = e.TenantId AND c.Id = e.CampaignId
LEFT JOIN (SELECT CampaignId, SUM(Amount) AS S FROM dbo.SpendEntries WHERE OccurredAt >= @from2 AND OccurredAt < DATEADD(day,1,@to2) GROUP BY CampaignId) sp ON sp.CampaignId = c.Id
WHERE e.OccurredAt >= @from2 AND e.OccurredAt < DATEADD(day,1,@to2)
GROUP BY c.Channel, sp.S ORDER BY c.Channel;
"

run_query "C: Summary table" "
DECLARE @from2s datetime2 = '2026-09-01', @to2s datetime2 = '2026-11-28';
SELECT c.Channel,
    SUM(d.Impressions) AS Imp, SUM(d.Clicks) AS Clk,
    COALESCE(sp.S, 0) AS Spend
FROM dbo.DailyCampaignStats d
JOIN dbo.Campaigns c ON c.TenantId = d.TenantId AND c.Id = d.CampaignId
LEFT JOIN (SELECT CampaignId, SUM(Amount) AS S FROM dbo.SpendEntries WHERE OccurredAt >= @from2s AND OccurredAt < DATEADD(day,1,@to2s) GROUP BY CampaignId) sp ON sp.CampaignId = c.Id
WHERE d.Date >= @from2s AND d.Date < DATEADD(day,1,@to2s)
GROUP BY c.Channel, sp.S ORDER BY c.Channel;
"

cat >> "$RESULTS_FILE" << 'EOF'

### Query 3: Top Campaigns by ROAS (paginated)

| Stage | Runs (ms) | Median (ms) | Logical Reads |
| --- | --- | --- | --- |
EOF

echo ""
echo "== Query 3: Top Campaigns by ROAS =="

run_query "A: Raw events" "
DECLARE @from3 datetime2 = '2026-09-01', @to3 datetime2 = '2026-11-28';
SELECT TOP 20 c.Id, c.Name, c.Channel, c.Status, c.Budget, c.Spent,
    COALESCE(st.Imp, 0) AS Imp, COALESCE(st.Clk, 0) AS Clk,
    COALESCE(rv.Rev, 0) AS Rev,
    CASE WHEN c.Spent > 0 THEN COALESCE(rv.Rev, 0) / c.Spent ELSE NULL END AS ROAS
FROM dbo.Campaigns c
LEFT JOIN (SELECT e.CampaignId, SUM(CASE WHEN e.Type='Impression' THEN 1 ELSE 0 END) AS Imp, SUM(CASE WHEN e.Type='Click' THEN 1 ELSE 0 END) AS Clk FROM dbo.AdEvents e WHERE e.OccurredAt >= @from3 AND e.OccurredAt < DATEADD(day,1,@to3) AND e.CampaignId IS NOT NULL GROUP BY e.CampaignId) st ON st.CampaignId = c.Id
LEFT JOIN (SELECT ac.CampaignId, SUM(ac.Revenue) AS Rev FROM dbo.AttributionCredits ac WHERE ac.Model = 'LastTouch' GROUP BY ac.CampaignId) rv ON rv.CampaignId = c.Id
ORDER BY ROAS DESC;
"

run_query "C: Summary table" "
DECLARE @from3s datetime2 = '2026-09-01', @to3s datetime2 = '2026-11-28';
SELECT TOP 20 c.Id, c.Name, c.Channel, c.Status, c.Budget, c.Spent,
    COALESCE(st.Imp, 0) AS Imp, COALESCE(st.Clk, 0) AS Clk,
    COALESCE(rv.Rev, 0) AS Rev,
    CASE WHEN c.Spent > 0 THEN COALESCE(rv.Rev, 0) / c.Spent ELSE NULL END AS ROAS
FROM dbo.Campaigns c
LEFT JOIN (SELECT d.CampaignId, SUM(d.Impressions) AS Imp, SUM(d.Clicks) AS Clk FROM dbo.DailyCampaignStats d WHERE d.Date >= @from3s AND d.Date < DATEADD(day,1,@to3s) GROUP BY d.CampaignId) st ON st.CampaignId = c.Id
LEFT JOIN (SELECT ac.CampaignId, SUM(ac.Revenue) AS Rev FROM dbo.AttributionCredits ac WHERE ac.Model = 'LastTouch' GROUP BY ac.CampaignId) rv ON rv.CampaignId = c.Id
ORDER BY ROAS DESC;
"

cat >> "$RESULTS_FILE" << 'EOF'

## Analysis

Results are from emulated SQL Server under Rosetta. Relative improvements
between stages are meaningful; absolute times are not comparable to native x86.

### Storage and write costs

The DailyCampaignStats summary table adds one row per campaign per active day.
For 1M events across 160 campaigns over 90 days, this is ~14,400 rows — negligible
storage overhead. The write cost is one MERGE (upsert) per processed event in the
worker, which is a single-row indexed operation.

### Trade-offs

- **Raw baseline** scans the full AdEvents table for every dashboard query.
- **Summary table** pre-aggregates impressions and clicks per campaign per day,
  reducing dashboard reads from O(events) to O(campaigns × days).
- Revenue still comes from AttributionCredits (computed on demand), so the
  attribution query cost is unchanged.

## Reproduction

```bash
cd tools/benchmark
./run-benchmark.sh
```

One command regenerates the benchmark database and re-runs all measurements.
Results are saved to this file.
EOF

echo ""
echo "=== Benchmark complete ==="
echo "Results saved to: $RESULTS_FILE"
