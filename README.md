<p align="center">
  <img src="docs/logo.png" alt="Vantage" width="80" />
</p>

<h1 align="center">Vantage</h1>

<p align="center">
  <strong>See further. Spend smarter.</strong>
</p>

<p align="center">
  A production-grade, multi-tenant advertising campaign management and analytics platform.<br/>
  Multi-model attribution · AI assistant powered by Qwen · Real-time event pipeline · Row-level security
</p>

<p align="center">
  <img src="https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet" alt=".NET 10" />
  <img src="https://img.shields.io/badge/Vue-3.5-4FC08D?logo=vuedotjs" alt="Vue 3" />
  <img src="https://img.shields.io/badge/Python-3.12-3776AB?logo=python" alt="Python 3.12" />
  <img src="https://img.shields.io/badge/SQL%20Server-2022-CC2927?logo=microsoftsqlserver" alt="SQL Server" />
  <img src="https://img.shields.io/badge/AI-Qwen%20via%20Groq-F55036" alt="Qwen AI" />
  <img src="https://img.shields.io/badge/Tests-122+-22C55E" alt="Tests" />
</p>

---

## Overview

Vantage is a full-stack advertising intelligence platform built across 15 development phases. It demonstrates enterprise patterns — multi-tenancy with row-level security, event-driven architecture, microservice attribution, and an AI analytics assistant — while remaining demo-ready on a single machine with one command.

**All data is synthetic.** This is not connected to any ad network.

---

## Quick Start

```bash
# 1. Generate environment variables
./scripts/setup-env.sh        # or: cp .env.example .env and fill placeholders

# 2. Start all 8 services
docker compose up --build -d

# 3. Open in browser
open http://127.0.0.1:8080
```

Login with any demo account (password for all: `Demo_Passw0rd!2026`):

| Email | Role | Tenant |
|---|---|---|
| `admin@alpha.test` | Agency Admin | Nova Digital |
| `manager@alpha.test` | Campaign Manager | Nova Digital |
| `viewer@alpha.test` | Advertiser Viewer | Nova Digital (Aster Mobile) |
| `admin@beta.test` | Agency Admin | Meridian Media |
| `manager@beta.test` | Campaign Manager | Meridian Media |
| `viewer@beta.test` | Advertiser Viewer | Meridian Media (Drift Travel) |

---

## Architecture

```
                                 ┌─────────────────────────────────────────┐
                                 │              Docker Compose             │
                                 │                                        │
browser ──► nginx :8080 ────┬──► │  web           Vue 3 SPA (Bun + Vite) │
                            │    │                                        │
                            ├──► │  api           ASP.NET Core (.NET 10)  │
                            │    │    │                                   │
                            │    │    ├──► SQL Server 2022 (RLS)          │
                            │    │    ├──► RabbitMQ (pub confirms + DLQ)  │
                            │    │    └──► attribution  Python / FastAPI  │
                            │    │                                        │
                            │    │  worker        Background consumers    │
                            │    │    ├──► SQL Server                     │
                            │    │    └──► RabbitMQ                       │
                            │    │                                        │
simulator ──X-Api-Key──► api│    │  setup         DB migrations + seeder  │
                            │    └─────────────────────────────────────────┘
                            │
                            └──► (optional) ELK: Logstash → Elasticsearch → Kibana
```

### Technology Stack

| Layer | Technology | Purpose |
|---|---|---|
| **API** | C# / .NET 10, ASP.NET Core, EF Core | REST API, JWT auth, rate limiting, OpenAPI |
| **Database** | SQL Server 2022 | Row-level security, least-privilege logins, EF Core migrations |
| **Frontend** | Vue 3, TypeScript 5.9, Vite 8, Tailwind CSS v4 | SPA with ECharts, GSAP animations, design tokens |
| **Messaging** | RabbitMQ 4.2 | Publisher confirms, retry queues, dead-letter handling |
| **Attribution** | Python 3.12, FastAPI, Pydantic v2 | Standalone microservice, 3 attribution models |
| **AI Assistant** | Qwen 3.8-27B via Groq API | Natural language analytics, chart generation |
| **Observability** | Elasticsearch + Logstash + Kibana | Structured JSON logging, pre-built dashboards |
| **Infrastructure** | Docker Compose, nginx, health probes | Single-command deployment, reverse proxy |
| **CI/CD** | GitHub Actions | Build, test, publish pipelines |

---

## Features

### Multi-Tenant Campaign Management

- **Three roles**: Agency Admin, Campaign Manager, Advertiser Viewer — each with scoped permissions
- **Row-level security** enforced at the SQL Server layer via `SESSION_CONTEXT` and security policies — tenants are physically isolated at the database level, not just the application level
- **Least-privilege database logins**: separate `sa` (bootstrap only), `adpilot_migrator` (schema changes), and `adpilot_app` (runtime) credentials
- **Full campaign lifecycle**: Draft → Active → Paused → Completed with status transition rules
- **Optimistic concurrency**: ETag/row-version conflict detection prevents lost updates
- **Spend ledger**: idempotent spend recording with budget cap enforcement and duplicate detection via request hashing

### Real-Time Event Ingestion Pipeline

```
External System ──X-Api-Key──► POST /api/v1/ingest/events
                                      │
                                      ▼
                               API validates + publishes
                                      │
                                      ▼
                              RabbitMQ (publisher confirms)
                                      │
                              ┌───────┴───────┐
                              ▼               ▼
                         Work Queue      Dead-Letter Queue
                              │               │
                              ▼               ▼
                      Worker processes   DeadLetterConsumer
                      (idempotent)       saves to FailedEvents
                              │
                              ▼
                        SQL Server
                   (dedup by EventId)
```

- API-key-authenticated endpoint for ad impressions, clicks, and conversions
- RabbitMQ with publisher confirms for guaranteed delivery
- Background worker with idempotent processing, automatic retries with exponential backoff, and dead-letter handling
- Event deduplication by payload hash — load-tested with 100K events and zero duplicates
- Failed events are surfaced in the UI with one-click retry

### Multi-Model Attribution Engine

The attribution service is a standalone Python/FastAPI microservice that receives customer journeys and returns credit allocations. It communicates with the .NET API via an internal service token over the Docker network — no public port is exposed.

**Three models**, switchable at query time:

| Model | Logic |
|---|---|
| **First-Touch** | 100% credit to the first eligible click |
| **Last-Touch** | 100% credit to the last eligible click |
| **Linear** | Equal credit split across all eligible clicks (remainder to last) |

- Eligible clicks: same advertiser + user reference, within 30 days before conversion, strictly before the conversion timestamp
- Fraction precision: 6 decimal places; money precision: 2 decimal places
- The last touch in every model absorbs the remainder so parts always sum exactly to the conversion revenue
- Full customer journey visualization per conversion in the UI
- Stale-detection: dashboard alerts when new events arrive after the last calculation
- Batch processing with configurable chunk size (500 conversions per API call)

### Analytics Dashboard

- **KPI cards**: Spend, Revenue, ROAS, Conversions, Impressions with period-over-period change indicators
- **Trend chart**: Spend & Revenue over time with **daily / weekly / monthly / quarterly / yearly** granularity switching
- **Channel breakdown**: performance comparison across Search, Social, Display, Video
- **Top campaigns table**: sortable with status badges and budget utilization bars
- **Spend distribution**: histogram of campaign spend buckets
- **Budget suggestion engine**: recommends reallocating budget from lowest-ROAS to highest-ROAS campaigns
- **Prefetched data**: dashboard, attribution, and budget data are prefetched in parallel the moment a user logs in — by the time they see the dashboard, the data is already cached

### AI Assistant — "Ask Vantage"

The AI assistant runs on **Qwen 3.8-27B** hosted on **Groq** for ultra-low-latency inference. It operates in two modes:

#### Guided Mode (Default, No External Dependency)

Server-side intent matching with 6 analytical tools:

| Tool | What It Does |
|---|---|
| `get_dashboard_summary` | KPI overview for the selected date range |
| `list_campaigns` | Campaign listing with status, spend, revenue |
| `get_campaign_performance` | Deep dive into a single campaign's metrics and trend |
| `compare_channels` | Side-by-side channel performance comparison |
| `compare_attribution_models` | First-touch vs. last-touch vs. linear comparison |
| `get_budget_suggestions` | AI-driven budget reallocation recommendations |

All numeric values come from server-built data cards — the assistant cannot hallucinate numbers.

#### Model Mode (Qwen via Groq)

When configured with a Groq API key (`VITE_GROQ_API_KEY`), the assistant uses **Qwen 3.8-27B** to:

- Understand natural language questions about campaign performance
- Reason about trends, anomalies, and optimization opportunities
- Generate Markdown-formatted responses with inline charts
- Access the same 6 analytical tools via function calling
- Maintain conversation context across multiple turns

The system prompt injects live platform data (advertisers, campaigns, channel metrics, attribution results) so the model answers with real numbers from the user's tenant.

**Example queries:**
- *"Which campaign has the best ROAS?"*
- *"Compare attribution models for Aster Mobile"*
- *"How should I reallocate budget across channels?"*
- *"What's the trend in conversions over the last 30 days?"*

### Frontend Performance

- **Aggressive prefetching**: on login, dashboard + advertisers + attribution results + conversions + budget suggestions are all fetched in parallel before navigation completes
- **Request deduplication**: in-flight request tracking prevents duplicate API calls when prefetch and view mount overlap
- **Cache-first reads**: if prefetch completed before the view mounts, data renders with zero network wait
- **Stale-while-revalidate**: API responses are cached in localStorage (30-min TTL) for instant subsequent visits
- **Code splitting**: ECharts (616KB) is in its own chunk, only loaded when a chart view is visited; login page downloads zero chart code
- **Instant session restore** (demo mode): user profile is persisted to localStorage so page refresh doesn't wait for a network round-trip
- **GSAP typewriter animation** on the login page for a polished first impression

### Security

- JWT access tokens (short-lived) + HTTP-only refresh token cookies (rotation on use)
- API key authentication for the ingestion endpoint (hashed, revocable)
- Internal service token for attribution microservice communication
- Row-level security at the database layer — even raw SQL can't cross tenant boundaries
- HMAC-based token comparison (timing-safe) for internal services
- Rate limiting on login, assistant chat, and ingestion endpoints
- Correlation IDs propagated from nginx through the full request chain

### Observability (Optional ELK Stack)

```bash
docker compose --profile observability up --build -d
```

- Structured JSON logging from API and Worker via Serilog
- Logstash pipeline ingests logs into Elasticsearch
- Pre-built Kibana dashboard (importable via saved objects)
- Correlation IDs link browser requests to backend logs
- Health endpoints: `/health/live` (liveness) and `/health/ready` (readiness with DB check)

---

## Repository Layout

```
├── src/
│   ├── AdPilot.Api/              API host, controllers, JWT auth, middleware
│   ├── AdPilot.Application/      Use cases, DTOs, assistant tools, validation
│   ├── AdPilot.Domain/           Entities, enums, attribution math, business rules
│   ├── AdPilot.Infrastructure/   EF Core, RabbitMQ publisher, Python client, security
│   ├── AdPilot.Worker/           Background event + dead-letter consumers
│   └── AdPilot.Setup/            Database provisioning, migrations, demo seeder
│
├── attribution/                  Python attribution microservice (FastAPI)
│   ├── app/main.py               API endpoints with Pydantic validation
│   ├── app/engine.py             Attribution split algorithms
│   └── tests/                    13 unit + API tests
│
├── web/                          Vue 3 SPA
│   ├── src/views/                12 views (Dashboard, Attribution, Assistant, etc.)
│   ├── src/lib/api.ts            API client with caching, prefetch, deduplication
│   ├── src/lib/groq.ts           Qwen/Groq AI integration
│   ├── src/stores/               Pinia stores (auth, UI)
│   └── e2e/                      Playwright smoke tests
│
├── tests/
│   ├── AdPilot.UnitTests/        67 unit tests
│   ├── AdPilot.IntegrationTests/ 36 integration tests (Testcontainers)
│   └── AdPilot.BddTests/         6 BDD scenarios (Reqnroll)
│
├── tools/
│   ├── simulator/                Event simulator for load testing
│   ├── load/                     k6 load tests (100K events)
│   ├── benchmark/                SQL performance benchmarks
│   ├── reseed/                   Re-seed tool for fresh demo data
│   └── cloud-setup/              Cloud deployment provisioning
│
├── infra/
│   ├── nginx/                    Reverse proxy configuration
│   ├── logstash/                 Log pipeline config
│   ├── kibana/                   Saved objects export
│   └── deploy/                   Deploy and rollback scripts
│
├── .github/workflows/
│   ├── ci.yml                    PR checks (build + test)
│   └── build-and-publish.yml     Container image publishing
│
├── compose.yaml                  Full stack (8 services)
└── vercel.json                   Vercel multi-service deployment config
```

---

## Tests

```bash
# Backend — 109 tests across 3 projects
dotnet test tests/AdPilot.UnitTests -c Release          # 67 unit tests
dotnet test tests/AdPilot.BddTests -c Release           # 6 BDD scenarios (Reqnroll)
dotnet test tests/AdPilot.IntegrationTests -c Release   # 36 integration (Testcontainers + SQL Server)

# Frontend — 18 tests + type checking
cd web && bun run typecheck && bun run test && bun run build

# Attribution — 13 tests
cd attribution && python3 -m pytest tests/ -v

# E2E smoke (requires running stack)
cd web && ADPILOT_URL=http://127.0.0.1:8080 bun run test:e2e

# Load test — 100K events, dedup verification
./tools/load/run-load-test.sh
```

**Total: 122+ automated tests** spanning unit, integration, BDD, E2E, and load testing.

---

## Deployment

### Local (Docker Compose)

```bash
docker compose up --build -d                            # full stack
docker compose --profile observability up --build -d    # with ELK
./infra/deploy/deploy-local.sh [tag]                    # health-gated deploy
./infra/deploy/rollback-local.sh [prev-tag]             # instant rollback
```

### Vercel

The project includes a `vercel.json` for multi-service deployment:
- **web** → Vite static site
- **api** → .NET container
- **attribution** → FastAPI (auto-detected)

API and attribution are connected via service bindings.

### Environment Variables

| Variable | Required | Description |
|---|---|---|
| `MSSQL_SA_PASSWORD` | Yes | SQL Server SA password |
| `APP_DB_PASSWORD` | Yes | Runtime database login password |
| `MIGRATOR_DB_PASSWORD` | Yes | Migration database login password |
| `JWT_SIGNING_KEY` | Yes | HMAC key for JWT tokens |
| `RABBITMQ_PASSWORD` | Yes | RabbitMQ password |
| `INTERNAL_SERVICE_TOKEN` | Yes | Token for API ↔ Attribution communication |
| `VITE_GROQ_API_KEY` | No | Groq API key for Qwen AI assistant |
| `DEMO_ENABLED` | No | Enable deterministic demo seeding (default: true) |

---

## Demo Seed Data

When `DEMO_ENABLED=true` (default), the setup container generates deterministic synthetic data:

- **2 agencies** (Nova Digital, Meridian Media) — fully isolated by row-level security
- **3 advertisers per agency** (e.g., Aster Mobile, Bloom Retail, Cobalt Finance)
- **5 campaigns per advertiser** across Search, Social, Display, and Video channels
- **90 days of events**: impressions, clicks, and conversions with realistic variance
- **Pre-calculated attribution credits** across all 3 models
- **Spend ledger entries** that reconcile exactly with campaign budgets
- **Audit log history** for campaign creation and attribution runs

The seeder uses a fixed random seed (`20261128`) for full reproducibility.

---

## Design Decisions

| Decision | Rationale |
|---|---|
| SQL Server with RLS over Postgres | Demonstrates enterprise multi-tenancy with `SESSION_CONTEXT` and security policies — tenants are isolated at the engine level |
| Separate attribution microservice | Keeps heavy numeric computation out of the .NET API; independently testable; language-appropriate (Python for math) |
| RabbitMQ over polling | Guaranteed delivery with publisher confirms; dead-letter handling; backpressure without spinning |
| Qwen 3.8-27B on Groq | Best cost/performance ratio for analytical Q&A; Groq's inference speed eliminates the "waiting for AI" delay |
| Guided-mode assistant as default | Zero external dependency — works without an API key; model mode is opt-in |
| Prefetch on login, not on page load | APIs require auth, so the earliest useful moment is right after the login response arrives |
| localStorage cache with TTL | Instant subsequent page loads without a service worker; 30-min TTL prevents stale data |
| Bun for frontend builds | 2-3x faster than Node for `install` and `build`; Vite handles the actual bundling |

See [docs/decisions.md](./docs/decisions.md) for the full rationale on each trade-off.

---

## Limits

- Synthetic data only — not connected to any real ad network or PII
- Single-machine deployment behind a loopback-bound port (production would add TLS, clustering, etc.)
- SQL Server amd64 image runs under Rosetta on Apple Silicon (slower cold start, ~30s)
- The AI assistant's system prompt contains a static data snapshot; it doesn't query the database in real time (guided-mode tools do)
- Remote CI workflows are defined but not yet verified against a GitHub-hosted runner

---

## License

This project is a portfolio demonstration. All code is original. No real advertising data, PII, or credentials are included.
