// AdPilot k6 Load Test (W13)
//
// Sends 100,000 unique events in batches of 500 via the ingestion API,
// then resends 10% as duplicates to verify deduplication.
//
// Usage:
//   k6 run --env API_URL=http://localhost:8080 --env API_KEY=ap_... tools/load/k6-load-test.js
//
// Or via the wrapper: ./tools/load/run-load-test.sh

import http from "k6/http";
import { check, sleep } from "k6";
import { Counter, Rate, Trend } from "k6/metrics";
import { uuidv4 } from "https://jslib.k6.io/k6-utils/1.4.0/index.js";

const API_URL = __ENV.API_URL || "http://localhost:8080";
const API_KEY = __ENV.API_KEY;
const TOTAL_EVENTS = parseInt(__ENV.TOTAL_EVENTS || "100000");
const BATCH_SIZE = parseInt(__ENV.BATCH_SIZE || "500");
const ADVERTISER_ID = __ENV.ADVERTISER_ID;
const CAMPAIGN_IDS = (__ENV.CAMPAIGN_IDS || "").split(",").filter(Boolean);
const DUPLICATE_RATIO = parseFloat(__ENV.DUPLICATE_RATIO || "0.1");

if (!API_KEY) {
  throw new Error("API_KEY env var is required");
}
if (!ADVERTISER_ID) {
  throw new Error("ADVERTISER_ID env var is required");
}
if (CAMPAIGN_IDS.length === 0) {
  throw new Error("CAMPAIGN_IDS env var is required (comma-separated)");
}

const totalBatches = Math.ceil(TOTAL_EVENTS / BATCH_SIZE);
const dupBatches = Math.ceil(TOTAL_EVENTS * DUPLICATE_RATIO / BATCH_SIZE);

const ingestErrors = new Counter("ingest_errors");
const ingestSuccess = new Counter("ingest_success");
const dupSuccess = new Counter("dup_success");
const ingestRate = new Rate("ingest_accepted_rate");
const batchLatency = new Trend("batch_latency_ms");

export const options = {
  scenarios: {
    ingest: {
      executor: "shared-iterations",
      vus: 10,
      iterations: totalBatches,
      maxDuration: "30m",
      exec: "ingestBatch",
    },
    duplicates: {
      executor: "shared-iterations",
      vus: 5,
      iterations: dupBatches,
      maxDuration: "10m",
      exec: "duplicateBatch",
      startTime: "25m",
    },
  },
  thresholds: {
    "ingest_accepted_rate": ["rate>0.95"],
    "batch_latency_ms": ["p(95)<10000"],
  },
};

// Pre-generate all event IDs so duplicates can reuse them
const allEventIds = [];
for (let i = 0; i < TOTAL_EVENTS; i++) {
  allEventIds.push(uuidv4());
}

function buildBatch(startIdx, count, eventIds) {
  const events = [];
  const baseTime = new Date("2026-11-28T00:00:00Z");

  for (let i = 0; i < count; i++) {
    const idx = startIdx + i;
    if (idx >= eventIds.length) break;

    const r = Math.random();
    let type, revenue, campaignId;

    if (r < 0.6) {
      type = "impression";
      revenue = 0;
      campaignId = CAMPAIGN_IDS[idx % CAMPAIGN_IDS.length];
    } else if (r < 0.9) {
      type = "click";
      revenue = 0;
      campaignId = CAMPAIGN_IDS[idx % CAMPAIGN_IDS.length];
    } else {
      type = "conversion";
      revenue = (Math.floor(Math.random() * 50000) / 100).toFixed(2);
      campaignId = undefined;
    }

    const event = {
      eventId: eventIds[idx],
      type: type,
      advertiserId: ADVERTISER_ID,
      userRef: `k6-user-${(idx % 500).toString().padStart(3, "0")}`,
      occurredAt: new Date(
        baseTime.getTime() - Math.floor(Math.random() * 86400 * 90) * 1000
      ).toISOString(),
    };
    if (revenue) event.revenue = parseFloat(revenue);
    if (campaignId) event.campaignId = campaignId;

    events.push(event);
  }
  return events;
}

export function ingestBatch() {
  const iterIdx = __ITER;
  const startIdx = iterIdx * BATCH_SIZE;
  const count = Math.min(BATCH_SIZE, TOTAL_EVENTS - startIdx);
  if (count <= 0) return;

  const events = buildBatch(startIdx, count, allEventIds);
  const correlationId = uuidv4();

  const res = http.post(`${API_URL}/api/v1/ingest/events`, JSON.stringify({ events }), {
    headers: {
      "Content-Type": "application/json",
      "X-Api-Key": API_KEY,
      "X-Correlation-ID": correlationId,
    },
    timeout: "30s",
  });

  batchLatency.add(res.timings.duration);

  const accepted = check(res, {
    "status is 202": (r) => r.status === 202,
  });

  if (accepted) {
    ingestSuccess.add(count);
    ingestRate.add(true);
  } else {
    ingestErrors.add(1);
    ingestRate.add(false);
    if (res.status !== 202) {
      console.warn(`Batch ${iterIdx}: HTTP ${res.status} - ${res.body.substring(0, 200)}`);
    }
  }
}

export function duplicateBatch() {
  const iterIdx = __ITER;
  const startIdx = iterIdx * BATCH_SIZE;
  const count = Math.min(BATCH_SIZE, Math.floor(TOTAL_EVENTS * DUPLICATE_RATIO) - startIdx);
  if (count <= 0) return;

  // Reuse the first N event IDs (these are duplicates)
  const events = buildBatch(startIdx, count, allEventIds);

  const res = http.post(`${API_URL}/api/v1/ingest/events`, JSON.stringify({ events }), {
    headers: {
      "Content-Type": "application/json",
      "X-Api-Key": API_KEY,
      "X-Correlation-ID": uuidv4(),
    },
    timeout: "30s",
  });

  const accepted = check(res, {
    "dup batch accepted": (r) => r.status === 202,
  });

  if (accepted) {
    dupSuccess.add(count);
  }
}

export function handleSummary(data) {
  const totalSent = data.metrics.ingest_success
    ? data.metrics.ingest_success.values.count
    : 0;
  const errors = data.metrics.ingest_errors
    ? data.metrics.ingest_errors.values.count
    : 0;
  const p95 = data.metrics.batch_latency_ms
    ? data.metrics.batch_latency_ms.values["p(95)"]
    : 0;
  const dups = data.metrics.dup_success
    ? data.metrics.dup_success.values.count
    : 0;

  const summary = {
    totalEventsSent: totalSent,
    duplicatesSent: dups,
    errors: errors,
    batchP95Ms: Math.round(p95),
    batchSize: BATCH_SIZE,
    concurrency: 10,
  };

  return {
    stdout: JSON.stringify(summary, null, 2) + "\n",
    "tools/load/k6-results.json": JSON.stringify(summary, null, 2),
  };
}
