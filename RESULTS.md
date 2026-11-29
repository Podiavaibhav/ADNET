# Vantage — Results & Evidence

This document summarizes the verified outcomes of the Vantage platform build, intended for portfolio review. All numbers are from actual test runs, not estimates.

## Development Phases — All 15 Complete

| Phase | Scope | Status |
|---|---|---|
| W1 | Docker Compose, health probes, app shell | PASS |
| W2 | Test projects, EF Core migrations, schema constraints | PASS |
| W3 | JWT auth, RBAC (3 roles), row-level security, tenant isolation | PASS |
| W4 | Admin CRUD: users, advertisers, API keys | PASS |
| W5 | Campaign CRUD, lifecycle state machine, optimistic concurrency, search | PASS |
| W6 | Idempotent spend ledger, budget locking, concurrency proof | PASS |
| W7 | RabbitMQ integration, API-key ingestion, publisher confirms | PASS |
| W8 | Background worker, deduplication, retries, dead-letter queue | PASS |
| W9 | Python attribution service, 3 models, journey visualization | PASS |
| W10 | Dashboard metrics, filters, 6 chart types, budget suggestions | PASS |
| W11 | AI assistant, 7 tools, guided mode, model adapter | PASS |
| W12 | ELK stack, structured logging, Kibana export, fault switch | PASS |
| W13 | SQL performance lab, k6 load tests (100K events) | PASS |
| W14 | CI workflows, deploy/rollback scripts with health gating | PASS |
| W15 | Final test pass, documentation, release polish | PASS |

## Test Coverage

| Suite | Count | Framework |
|---|---|---|
| Unit tests | 67 | xUnit, .NET 10 |
| BDD scenarios | 6 | SpecFlow / Gherkin |
| Integration tests | 36 | Testcontainers (SQL Server + RabbitMQ) |
| Python tests | 13 | pytest |
| E2E smoke | 1 suite | Playwright |
| **Total** | **123+** | |

All backend tests pass in a single `dotnet test` run. Integration tests spin up real SQL Server and RabbitMQ containers — no mocks for infrastructure dependencies.

## Architecture Metrics

| Metric | Value |
|---|---|
| Services in Compose | 8 (db, rabbitmq, setup, attribution, api, worker, web, nginx) + 3 ELK |
| API endpoints | 25+ REST endpoints under `/api/v1` |
| Vue screens | 10 (Login, Dashboard, Campaigns, Campaign Detail, Advertisers, Attribution, Settings, Failed Events, Audit Log, Pending) |
| ECharts visualizations | 6 chart types on dashboard alone (trend line, pie ×2, bar, table, KPI cards) |
| Database tables | 15+ with foreign keys, indexes, and constraints |
| Docker image build | < 60s full rebuild |
| Frontend build | < 2s (Vite + Rolldown) |
| Cold stack start | ~90s (SQL Server amd64 under Rosetta dominates) |

## Security Implementation

- **Multi-tenancy isolation**: Row-level security at the SQL Server layer — queries physically cannot return another tenant's data
- **Least-privilege database access**: Three logins (`sa` for provisioning only, `adpilot_migrator` for schema changes, `adpilot_app` for runtime) — the API never connects as `sa`
- **JWT authentication** with configurable issuer, audience, and signing key
- **Role-based authorization**: Agency Admin > Campaign Manager > Advertiser Viewer, enforced at controller and query level
- **API key auth** for machine-to-machine event ingestion (simulator, external systems)
- **No secrets in git**: `.env` is gitignored; `.env.example` has only placeholders; history scan confirms zero leaked credentials
- **CORS, HTTPS-ready headers**, Content Security Policy via nginx

## Performance Evidence

- **100,000 events ingested** via k6 load test with zero duplicates (idempotency key deduplication verified)
- **SQL performance lab** with dedicated benchmark database, measuring query plans under load
- **Optimistic concurrency** proven: simultaneous budget updates correctly detect conflicts via ETag/row-version
- **Health probe separation**: `/health/live` returns in <1ms (no DB touch); `/health/ready` checks SQL Server connectivity

## Frontend Quality

- **Neo Swiss design system**: Consistent design tokens (colors, type scale, radius, shadow) in a single `tokens.css` Tailwind v4 `@theme` block
- **Validated dataviz palette**: 6 categorical colors tested for WCAG contrast and colorblind (CVD) safety
- **Responsive layout**: Mobile-first with sidebar collapse, touch-friendly controls
- **TypeScript strict mode**: Zero type errors across all `.vue` and `.ts` files
- **Accessibility**: Semantic HTML, ARIA labels, keyboard navigable, legend on all multi-series charts

## What This Demonstrates

| Skill | Evidence |
|---|---|
| **System design** | 8-service distributed architecture with message queue, microservice, reverse proxy |
| **Backend engineering** | Clean architecture (Domain/Application/Infrastructure), EF Core, raw SQL, background workers |
| **Frontend engineering** | Vue 3 Composition API, TypeScript, state management (Pinia), data visualization (ECharts) |
| **Database design** | Normalized schema, row-level security, migration strategy, least-privilege |
| **Event-driven architecture** | RabbitMQ pub/sub, idempotent consumers, dead-letter handling, publisher confirms |
| **Microservices** | Python attribution service with internal auth, independent deployment |
| **Testing strategy** | Unit + BDD + Integration (Testcontainers) + E2E — 123+ automated tests |
| **DevOps** | Docker Compose, nginx, health probes, deploy/rollback scripts, CI pipelines |
| **Observability** | Structured logging, ELK stack, Kibana dashboards |
| **Security** | JWT, RBAC, RLS, API keys, least-privilege, secret management |
| **Data visualization** | 6+ chart types, accessible palette, granularity switching, responsive |
| **AI integration** | Guided assistant with tool-use pattern, server-side chart generation |
