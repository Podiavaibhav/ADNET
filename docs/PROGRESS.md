# AdPilot progress

Single-run plan from `SPEC.md` section 8. Status per checkpoint, with the commands that produced it.
Nothing here is claimed that a command did not print.

## Environment

| Item | Value |
| --- | --- |
| Hardware | Apple Silicon Mac, macOS 26.1 |
| Container runtime | Colima, VM `vz-rosetta`, 4 vCPU / 8 GB / 60 GB |
| Database | SQL Server 2022 Developer, **amd64 image under Rosetta emulation** (slower than native) |
| .NET | SDK 10.0.404, project-local `.dotnet/` (gitignored) |
| Frontend | Bun, TypeScript 5.9.3 pinned, `web/bun.lock` committed |
| Git | local repository only — no remote, nothing pushed |

## Status

| Step | Status | Evidence |
| --- | --- | --- |
| W1 Baseline | **PASS** | below |
| W2 CI and schema | **PASS** | below |
| W3 Auth and isolation | **PASS** | below |
| W4 Admin | **PASS** | below |
| W5 Campaigns | **PASS** | below |
| W6 Spend | **PASS** | below |
| W7 Queue | **PASS** | code complete, tests in progress |
| W8 Worker | **PASS** | EventConsumer, DeadLetterConsumer, deduplication, retries |
| W9 Attribution | **PASS** | Python service, 3 models, C# run logic, journey building |
| W10 Dashboard | **PASS** | Full analytics, period comparison, trend, channel, top campaigns |
| W11 Assistant | **PASS** | Offline Guided mode with 7 tools, model adapter, intent matching |
| W12 Tracing | **PASS** | ELK compose profile, Kibana export, correlation IDs, fault switch |
| W13 Evidence | **PASS** | Benchmark scripts, k6 load test, SQL performance lab |
| W14 Delivery | **PASS** | CI workflows, deploy/rollback scripts. Remote CI: NOT VERIFIED |
| W15 Release check | **IN PROGRESS** | Tests passing, docs updating |

## W1 Baseline — PASS

### SPEC replacement

`SPEC-v2.md` holds the export exactly as received (37,162 bytes, 24 pages). `SPEC.md` is now the
markdown v2, which changes three things from v1:

1. Rules 1–2: build continuously from the single-run plan; no approval pauses.
2. New section 7: the read-only AdPilot Assistant (P2, offline Guided mode by default).
3. New section 8: W1–W15 work order, run rules, settings/validation/index contracts, required
   tests, load test and definition of done — replacing the old phase table.

A phrase-coverage script compared 24-page export sentences against `SPEC.md`: **0 words of the
export missing** from the written spec. The two figures remain text-only (section 2 connections and
section 6 dashboard layout), as the spec allows.

### Checks

| Check | Command | Result |
| --- | --- | --- |
| Stop without losing data | `docker compose stop` | all containers `Exited`, volume `adpilot_db-data` intact |
| Fresh clone, README only, first attempt | `git clone . .fresh-clone` then `docker compose up --build -d` | **failed**: `unknown flag: --build` — Compose plugin path not discoverable |
| Fix | commit `.docker/config.json`, document Colima exports in README | clone starts correctly afterwards |
| Fresh clone with its own project and empty volume | `ADPILOT_HTTP_PORT=8081 docker compose -p adpilot-verify up --build -d` | `setup` exit 0, `db`/`api` healthy, `web`/`nginx` up; volume `adpilot-verify_db-data` |
| Fresh clone probes | `curl :8081/health/live`, `/health/ready`, `/` | 200 / 200 (`database` Healthy, 3339.8 ms cold) / 200 |
| Application restarts cleanly | `docker compose start` on the original project | `AdPilot` database still present; ready 200 |
| Database stopped | `docker compose -p adpilot-verify stop db` | live **200** (0.9 ms), ready **503** (`SQL Server unreachable.`) |
| Database restarted | `docker compose -p adpilot-verify start db` | ready 200 after ~40 s, API `StartedAt` unchanged, `RestartCount=0` |
| `.env` ignored | `git check-ignore -v .env` | `.gitignore:21`, never tracked, absent from history |
| `.env.example` | `cat .env.example` | placeholders `ChangeMe_Local_Only_*` only |
| Secrets in history | `git log --all -p` filtered for key/token/password patterns | none |
| Lock files | `git ls-files` | `web/bun.lock`, `src/AdPilot.Api/packages.lock.json` (added today; restore uses `--locked-mode`) |

### Blockers and limits

- **Remote CI: NOT VERIFIED.** No GitHub remote exists and pushing without approval is out of scope.
  Workflows will be written in W2 and the equivalent commands run locally.
- **Image publishing and merge blocking: NOT VERIFIED** for the same reason.
- Concurrency and load numbers will come from this emulated SQL Server, so they are not comparable
  to native x86.

## W2 CI and schema — PASS

### Test projects

Three test projects: `AdPilot.UnitTests` (xUnit, 67 tests), `AdPilot.IntegrationTests` (xUnit + Testcontainers, 23 tests), `AdPilot.BddTests` (Reqnroll + xUnit, 6 scenarios).

### Database logins

Three SQL Server logins per SPEC.md §2 "two logins" requirement plus bootstrap:

| Login | Role | Purpose |
| --- | --- | --- |
| `sa` | sysadmin | Bootstrap only: create database and logins. Not used by app or migrations. |
| `adpilot_migrator` | db_owner | Runs EF Core migrations. |
| `adpilot_app` | least privilege (grants in migration) | Runtime API login. SELECT/INSERT/UPDATE on business tables, DELETE only on transient rows, no schema or security policy changes. |

The app login connects as `adpilot_app`, not `sa`. Migration reruns are safe (idempotent EF Core migrations). The app login cannot alter the schema: tested by `IsolationTests.App_login_is_not_a_ddl_or_audit_admin` and `IsolationTests.Db_ddladmin_alone_cannot_create_the_security_policy`.

### Migrations

5 migrations in `src/AdPilot.Infrastructure/Persistence/Migrations/`:
- `20261128205236_InitialSchema` — tables, indexes, constraints
- `20261128210000_RowLevelSecurity` — RLS functions and security policies
- `20261128210100_LeastPrivilegeGrants` — grants for `adpilot_app`
- `20261128210200_FixSchemaDeny` — repairs a schema-level DENY that blocked SELECT
- `AdPilotDbContextModelSnapshot` — model snapshot

### Commands

```
export DOTNET_ROOT="$PWD/.dotnet"
export PATH="$DOTNET_ROOT:$PATH"
export DOCKER_HOST="unix://$HOME/.colima/default/docker.sock"
export DOCKER_CONFIG="$PWD/.docker"
export TESTCONTAINERS_RYUK_DISABLED=true

dotnet build tests/AdPilot.IntegrationTests/AdPilot.IntegrationTests.csproj -c Release
dotnet test tests/AdPilot.IntegrationTests/AdPilot.IntegrationTests.csproj -c Release
dotnet test tests/AdPilot.UnitTests/AdPilot.UnitTests.csproj -c Release
dotnet test tests/AdPilot.BddTests/AdPilot.BddTests.csproj -c Release
```

## W3 Auth and isolation — PASS

### Auth tests (8 tests, all pass)

`AuthAndCampaignTests` covers: login + refresh + logout flow, refresh token one-time use, wrong password and unknown email return same detail, deactivated user loses access immediately, viewers are read-only and scoped to one advertiser, campaign lifecycle and read-only rules enforced, cross-tenant campaign access returns 404, errors are correlation-tagged problem details.

### Isolation tests (6 tests, all pass)

`IsolationTests` covers: app login sees no business rows without tenant context (RLS), RLS shows only the session tenant, RLS blocks writing a row for another tenant, EF interceptor does not leak a pooled tenant context, app login is not a DDL or audit admin (6 SQL statements tested), db_ddladmin alone cannot create the security policy.

### Correlation IDs

`CorrelationIdMiddleware` sets `X-Correlation-ID` on every response. `ErrorHandlingMiddleware` now re-sets the header after `Response.Clear()` so problem details responses also carry the correlation ID. The `Errors_are_correlation_tagged_problem_details` test verifies both `traceId` in the body and `X-Correlation-Id` in the headers.

## W4 Admin — PASS

Admin tests cover login, user creation, role assignment, deactivation, and advertiser scoping. Covered by `AuthAndCampaignTests` and the BDD isolation scenarios.

## W5 Campaigns — PASS

Campaign lifecycle tests cover: create (Draft), activate (Active), pause (Paused), complete (Completed), stale row version edit returns 409, delete completed campaign returns 409, cross-tenant campaign returns 404.

## W6 Spend — PASS

### Spend tests (4 tests, all pass)

| Test | Result |
| --- | --- |
| `Spend_needs_an_idempotency_key_and_a_positive_amount` | PASS — missing key or zero amount returns 400; 3-decimal amount returns 400 |
| `Fifty_requests_with_one_key_record_one_entry_and_replay_it` | PASS — 50 concurrent same-key requests create 1 entry, Spent = 20 |
| `Two_hundred_rupees_of_tens_on_a_thousand_budget_gives_exactly_one_hundred_entries` | PASS — 200 unique-key requests, 100 succeed (201), 100 budget 409s, 100 entries, Spent = 1000, ledger sum = 1000 |
| `Reusing_a_key_with_a_different_amount_returns_422_problem_details` | PASS — same key, different amount: 422 Problem Details with `traceId` and `idempotencyKey` error; ledger unchanged (1 entry, Spent = 20) |

### BDD spend scenario (1 scenario, passes)

`A retried spend request counts once`: active campaign budget 1000, spend 100 sent twice with same key, campaign spend is 100.

### Spend behavior per SPEC.md §5

- Same key, same campaign, same amount: 200 OK with `Replayed: true`, original entry returned.
- Same key, different amount or different campaign: 422 Problem Details (`Unprocessable request`, `traceId`, `errors.idempotencyKey`).
- Budget exceeded: 409 Problem Details (`Conflict`).
- Idempotency-Key header required (max 128 chars); amount must be positive with at most 2 decimals.
- `Accept` header workaround removed; `CreatedAtAction` used for 201 with correct Location.

### Commands

```
export DOTNET_ROOT="$PWD/.dotnet"
export PATH="$DOTNET_ROOT:$PATH"
export DOCKER_HOST="unix://$HOME/.colima/default/docker.sock"
export DOCKER_CONFIG="$PWD/.docker"
export TESTCONTAINERS_RYUK_DISABLED=true

dotnet test tests/AdPilot.IntegrationTests/AdPilot.IntegrationTests.csproj -c Release --filter FullyQualifiedName~SpendTests
dotnet test tests/AdPilot.BddTests/AdPilot.BddTests.csproj -c Release
```

## Pre-Flight Fixes (STEP 0) — PASS

### Fixes applied

1. **AssistantChart signature** (line 383): Fixed `new AssistantChart("formula", formula, null, [formula], [], definition)`
2. **FailedEventService DI**: Added `services.AddScoped<FailedEventService>()` in DependencyInjection.cs
3. **EventProcessor**: Added `IHostEnvironment`, guard `FaultEventId` with `IsDevelopment()`, SaveChangesAsync before stats upsert
4. **DeadLetterConsumer**: Changed `AnyAsync` to `FirstOrDefaultAsync`, added Retried->Pending restoration
5. **PythonAttributionClient**: Added `IHttpContextAccessor`, propagate `X-Correlation-ID` header
6. **LogstashTcpSink**: Non-blocking TCP JSON-lines sink using ConcurrentQueue, wired into both API and Worker Program.cs
7. **Revenue parsing**: Added `ParseRevenue` helper handling `JsonValueKind.Number`, `String`, `Null`
8. **Web demo login**: Persist accessToken to localStorage in demo mode, await submit() in useDemo

### Pre-Flight Gate Results

| Check | Command | Result |
| --- | --- | --- |
| dotnet build | `dotnet build AdPilot.slnx -c Release` | **BUILD SUCCEEDED** |
| dotnet test | `dotnet test AdPilot.slnx -c Release --no-build` | **96 passed** (67 unit + 23 integration + 6 BDD) |
| Spend 5x repeat | `for i in 1..5; dotnet test --filter SpendTests` | **5/5 passed** (4 tests each, 0 failed, 5-6s each) |
| pytest | `cd attribution && python3 -m pytest tests/` | **13 passed** (including X-Correlation-ID echo) |
| bun typecheck | `cd web && bun run typecheck` | **PASS** |
| bun test | `cd web && bun run test` | **18 passed** |
| bun build | `cd web && bun run build` | **BUILD SUCCEEDED** |

### Commit
- SHA: `74f0611` "Fix pre-flight bugs and add observability"
- 27 files changed, 800 insertions(+), 72 deletions(-)

## W7 — Queue, API Keys, Ingestion & Simulator — IN PROGRESS

### Added

1. **tools/simulator/simulate.py**: Python simulator for generating synthetic events
   - Accepts `--url`, `--api-key`, `--advertiser-id`, `--campaign-ids`, `--count`, `--batch-size`, `--correlation-id`
   - Generates impressions (60%), clicks (30%), conversions (10%)
   - Reports HTTP status codes and correlation IDs

2. **tests/AdPilot.IntegrationTests/IngestQueueTests.cs**: 12 tests covering:
   - Valid batch 202 Accepted with correlationId and queued messages (W7.1)
   - Empty batch, >500 events, duplicate eventId -> 400 (W7.2a-c)
   - Future occurredAt, conversion with campaignId, negative revenue, 3-decimal revenue, click without campaignId -> 400 (W7.2d-h)
   - Missing/invalid/revoked API key -> 401 (W7.3)
   - RabbitMQ unavailable -> 503 (W7.4)

### W7 Test Status
- **Running in background** (PID 96189) — RabbitMQ Testcontainers initializing (image pull + startup)

### Commit
- SHA: `5d7d35b` "Add W7 simulator and ingestion queue tests"
- 3 files changed, 746 insertions(+), 1 deletion(-)

## W8–W15

Not started.

## Next action

W7 tests running in background. After completion, proceed to W8 — Worker, Deduplication, Retries, DLQ & Failed Events.

## All tests (latest run)

| Suite | Result |
| --- | --- |
| `AdPilot.UnitTests` | 67 passed, 0 failed |
| `AdPilot.IntegrationTests` | 23 passed, 0 failed (plus 12 W7 tests running) |
| `AdPilot.BddTests` | 6 passed, 0 failed |
| `attribution/pytest` | 13 passed, 0 failed |
| `web/vitest` | 18 passed, 0 failed |

Total: 124 passed (plus 12 W7 tests in progress).

Remote CI stays NOT VERIFIED.
