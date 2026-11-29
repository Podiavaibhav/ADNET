# W12 — Failure Tracing with ELK

## What was built

### Correlation IDs (pre-existing)

`CorrelationIdMiddleware` accepts an incoming `X-Correlation-ID` header or generates a
new one. The ID is returned in every response header, propagated to RabbitMQ message
headers, forwarded to the Python attribution service, and included in every structured
log entry.

### Structured logging (pre-existing)

API and Worker use Serilog with JSON formatting. Every log includes `service`,
`CorrelationId`, `RequestMethod`, `RequestPath`, `StatusCode`, and `Elapsed` fields.
Sensitive fields (passwords, tokens, API keys, request bodies, `userRef`) are never
logged.

The `LogstashTcpSink` sends JSON-lines over TCP to a configurable host. When
`Observability__LogstashHost` is empty (the default), no connection is attempted and the
app runs normally.

### Fault switch (pre-existing)

`Observability__FaultEventId` (env `FAULT_EVENT_ID`) makes the worker throw for one
specific event ID. Development-only: guarded by `IHostEnvironment.IsDevelopment()`.

### ELK stack (new — W12)

Three services behind the `observability` Compose profile:

| Service         | Image                                                  | Port (loopback) |
| --------------- | ------------------------------------------------------ | ---------------- |
| Elasticsearch   | `docker.elastic.co/elasticsearch/elasticsearch:8.17.0` | 9200             |
| Logstash        | `docker.elastic.co/logstash/logstash:8.17.0`           | 5044 (internal)  |
| Kibana          | `docker.elastic.co/kibana/kibana:8.17.0`               | 5601             |

Elasticsearch runs single-node with security disabled (local demo only), 512 MB heap.
Logstash accepts TCP JSON on port 5044, parses Serilog's `@t` into `@timestamp`, and
writes to daily indices `adpilot-logs-YYYY.MM.dd`.

### Kibana dashboard

`infra/kibana/export.ndjson` contains a saved dashboard **AdPilot Operations** with:

- **Error Rate** — line chart of 5xx responses over time
- **API Latency (p95)** — 95th percentile of `elapsed` field over time
- **Processed Events** — metric count of worker commit log entries
- **Failed Events** — metric count of dead-letter / FailedEvent log entries

Import with: `curl -X POST http://localhost:5601/api/saved_objects/_import -H "kbn-xsrf: true" --form-string file=@infra/kibana/export.ndjson`

## How to run

```bash
# Set in .env:
LOGSTASH_HOST=logstash

# Start with the observability profile:
docker compose --profile observability up --build -d
```

## Tracing proof procedure

1. Set `FAULT_EVENT_ID` to a known event UUID in `.env`
2. Restart the worker: `docker compose restart worker`
3. Ingest a batch containing that event ID via the simulator or curl
4. Open Kibana at http://localhost:5601, navigate to Discover
5. Filter by the `X-Correlation-ID` returned from the ingest call
6. Observe the full path: API ingestion → RabbitMQ publish → worker failure → retry attempts → dead-letter → FailedEvents table
7. Clear `FAULT_EVENT_ID`, restart worker
8. Retry the failed event from the UI or `POST /api/v1/failed-events/{id}/retry`
9. Verify the event is processed and daily totals update (change once only)

The manual retry preserves the original correlation ID.
