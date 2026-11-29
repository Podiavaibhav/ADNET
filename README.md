# Vantage

> **See further. Spend smarter.**

A production-grade, multi-tenant advertising campaign management and analytics platform. Built end-to-end as a full-stack portfolio project spanning 15 development phases — from infrastructure and auth through real-time event ingestion, multi-model attribution, and an AI-powered analytics assistant.

**All data is synthetic.** This is not connected to any ad network. Demo-ready on a single machine with one command.

## Quick Start

```bash
cp .env.example .env          # fill in the placeholder passwords
docker compose up --build -d   # starts 8 services
open http://127.0.0.1:8080
```

Login: `manager@alpha.test` / `Demo_Passw0rd!2026`

## Architecture

```
browser ──► nginx :8080 ──┬──► web          Vue 3 SPA (static files)
                          ├──► api          ASP.NET Core Web API
                          └──► swagger      (Development only)

simulator ──X-Api-Key──► api ──► SQL Server 2022
                          ├──► RabbitMQ ──► worker ──► SQL Server
                          └──► attribution  Python / FastAPI

api + worker ──JSON──► Logstash ──► Elasticsearch ──► Kibana
```

| Layer | Stack |
|---|---|
| **API** | C# / .NET 10, ASP.NET Core, EF Core, OpenAPI |
| **Database** | SQL Server 2022 (row-level security, least-privilege logins) |
| **Frontend** | Vue 3 Composition API, TypeScript 5.9, Vite 8, Tailwind CSS v4, ECharts |
| **Messaging** | RabbitMQ with publisher confirms, dead-letter queues |
| **Attribution** | Python 3.12+, FastAPI, 3 attribution models |
| **Observability** | Elasticsearch + Logstash + Kibana (ELK) |
| **Infrastructure** | Docker Compose, nginx reverse proxy, health probes |

## Key Features

### Multi-Tenant Campaign Management
- Role-based access (Agency Admin, Campaign Manager, Advertiser Viewer) with JWT auth
- Row-level security enforced at the database layer — tenants cannot see each other's data
- Full campaign lifecycle: Draft, Active, Paused, Completed, Archived
- Optimistic concurrency with ETag/row-version conflict detection

### Real-Time Event Ingestion Pipeline
- API-key-authenticated event endpoint for ad impressions, clicks, and conversions
- RabbitMQ message queue with publisher confirms for guaranteed delivery
- Background worker with idempotent processing, automatic retries, and dead-letter handling
- Deduplication by event ID — 100K events load-tested with zero duplicates

### Multi-Model Attribution Engine
- Three models: Last-Touch, First-Touch, Linear — switchable at query time
- Standalone Python/FastAPI microservice with internal service token auth
- Full customer journey visualization per conversion
- Stale-detection: dashboard alerts when new events arrive after last calculation

### Analytics Dashboard (Neo Swiss Design)
- KPI cards: Spend, Revenue, ROAS, Conversions with period-over-period change
- Spend & Revenue trend chart with **daily / weekly / monthly / quarterly / yearly** granularity switching
- Channel performance breakdown: spend pie, ROAS bar, conversions pie
- Detailed channel table with color-coded performance indicators
- Budget suggestion engine for advertisers based on historical performance
- Responsive, accessible, Neo Swiss design system with design tokens

### AI Assistant ("Ask Vantage")
- Guided-mode assistant with 7 built-in analytical tools
- Server-side chart generation — the client renders only what the API returns
- Context-aware: answers are scoped to the user's tenant and selected filters

### Observability & Operations
- Structured JSON logging to ELK stack (optional Compose profile)
- Kibana dashboard export for pre-built log views
- Liveness probe (`/health/live`) and readiness probe (`/health/ready`)
- Deploy and rollback scripts with automatic health-check gating
- CI workflows for build, test, and publish

## Repository Layout

```
src/AdPilot.Api/            API host, controllers, auth middleware
src/AdPilot.Application/    Use cases, validation, DTOs
src/AdPilot.Domain/         Entities, enums, business rules
src/AdPilot.Infrastructure/ EF Core, raw SQL queries, RabbitMQ publisher
src/AdPilot.Worker/         Background event consumers
src/AdPilot.Setup/          Database provisioning (idempotent)
attribution/                Python attribution microservice
web/                        Vue 3 SPA (TypeScript, Tailwind, ECharts)
infra/                      nginx, Kibana export, Logstash config, deploy scripts
tools/                      Seed data, event simulator, SQL benchmark, k6 load tests
tests/                      Unit (67), BDD (6), Integration (36), E2E, Python (13)
.github/workflows/          CI and build-publish pipelines
```

## Tests

```bash
# Backend — 109 tests across 3 projects
dotnet test tests/AdPilot.UnitTests -c Release          # 67 unit tests
dotnet test tests/AdPilot.BddTests -c Release           # 6 BDD scenarios
dotnet test tests/AdPilot.IntegrationTests -c Release   # 36 integration (Testcontainers)

# Frontend
cd web && bun run typecheck && bun run test && bun run build

# Attribution
cd attribution && python3 -m pytest tests/ -v           # 13 tests

# E2E smoke (requires running stack)
cd web && ADPILOT_URL=http://127.0.0.1:8080 bun run test:e2e
```

## Demo Accounts

Password for all: `Demo_Passw0rd!2026`

| Email | Role | Tenant |
|---|---|---|
| `admin@alpha.test` | Agency Admin | Nova Digital |
| `manager@alpha.test` | Campaign Manager | Nova Digital |
| `viewer@alpha.test` | Advertiser Viewer | Nova Digital |
| `admin@beta.test` | Agency Admin | Meridian Media |
| `manager@beta.test` | Campaign Manager | Meridian Media |
| `viewer@beta.test` | Advertiser Viewer | Meridian Media |

## Observability

```bash
docker compose --profile observability up --build -d    # adds ELK
curl -X POST http://localhost:5601/api/saved_objects/_import \
  -H "kbn-xsrf: true" --form-string file=@infra/kibana/export.ndjson
```

## Performance & Load Testing

```bash
./tools/benchmark/run-benchmark.sh      # SQL perf lab (separate database)
./tools/load/run-load-test.sh           # k6: 100K events, dedup verification
```

## Deployment

```bash
./infra/deploy/deploy-local.sh [tag]           # health-gated deploy
./infra/deploy/rollback-local.sh [prev-tag]    # instant rollback
```

## Design Decisions

See [docs/decisions.md](./docs/decisions.md) for trade-offs on:
- SQL Server on Apple Silicon (Rosetta emulation)
- Least-privilege database logins (`adpilot_app` vs `adpilot_migrator` vs `sa`)
- RabbitMQ over polling for event ingestion
- Offline-first AI assistant (no external LLM dependency)
- Neo Swiss design system with Tailwind v4 `@theme` tokens

## Limits

- Synthetic data only — no real ad spend or PII
- Single-machine deployment behind a loopback-bound port
- SQL Server amd64 image runs under Rosetta on Apple Silicon (slower cold start)
- Remote CI workflows are defined but not verified against a GitHub remote
