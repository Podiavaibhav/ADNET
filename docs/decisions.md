# Decisions

Chronological record of decisions, the alternatives rejected and what each one costs.
Each phase appends here.

## Phase 0 — Foundation

### D-001 Modular monolith plus one worker and one Python service

Taken from the spec. One ASP.NET Core solution with Api / Application / Domain / Infrastructure
projects, a separate Worker project and a FastAPI service for attribution.

*Rejected:* microservices per domain. They add network failure modes and deployment overhead for a
solo demo, and the spec puts microservices out of scope.

*Cost:* the solution must keep module boundaries honest by convention (project references), because
nothing physically prevents Api calling into Infrastructure internals.

### D-002 Project-local .NET SDK instead of a system install

The machine had no .NET SDK. The SDK (10.0.404) is installed into `.dotnet/` inside the repository
with `dotnet-install.sh --install-dir`, so no `sudo` and no system-wide change was needed. `.dotnet/`
is gitignored and is not part of the build.

*Cost:* a new contributor must either install .NET 10 themselves or run the same install command.
The README documents both paths.

### D-003 TypeScript pinned to 5.9.3

`bun add` resolved TypeScript 7.0.2 (current `latest`). `vue-tsc` 3.3.14 — the current release —
resolves `typescript/lib/tsc`, which TypeScript 7 no longer exports, so `vue-tsc` crashed with
`ERR_PACKAGE_PATH_NOT_EXPORTED` before any type was checked.

TypeScript is pinned to the latest release that `vue-tsc` actually supports (5.9.3). This is the
"latest compatible stable" rule from the spec, not a downgrade for convenience. Revisit when a
`vue-tsc` release supports TypeScript 7.

*Cost:* newer TypeScript language features are unavailable in `web/` until `vue-tsc` catches up.

### D-004 Tailwind CSS v4 with CSS-first design tokens

Tokens are declared once in `web/src/styles/tokens.css` inside a Tailwind `@theme` block, which
generates utilities (`bg-page`, `text-ink-secondary`, `rounded-card`, `text-figure`).

*Rejected:* a `tailwind.config.js` theme object (v3 style) — v4 prefers CSS, and the tokens stay
usable from plain CSS and future chart code.

*Cost:* token names become part of the design system; renaming one is a code change, not config.

### D-005 Split liveness and readiness, with readiness owning the database check

`/health/live` runs no checks at all (`Predicate = _ => false`), so it answers while dependencies are
down. `/health/ready` runs the `database` check and returns 503 when SQL Server is unreachable.

*Rejected:* one health endpoint. A single endpoint that includes the database makes a container
orchestrator restart a healthy API because the database is briefly unavailable.

*Cost:* two probes to wire in Compose, CI and the deploy workflow.

### D-006 Hand-written SQL Server readiness check

`Microsoft.Data.SqlClient` opens a connection with a 3-second connect timeout and runs `SELECT 1`.
The check is ~40 lines and returns a fixed description, so connection details never reach the
response body. The exception text is intentionally not surfaced.

*Rejected:* `AspNetCore.HealthChecks.SqlServer`, a community package, for one statement and a
connection string read. Also rejected: EF Core `CanConnectAsync`, because Phase 0 has no DbContext
and the check would then depend on the ORM.

### D-007 Single public entry point through nginx

nginx serves `/` from the web container, proxies `/api/` and `/health/` to the API, and echoes
`X-Correlation-ID`. Only nginx publishes a host port, bound to `127.0.0.1` for local demos.

*Cost:* an extra hop and one more container to keep configured; in exchange the browser has one
origin (no CORS configuration) and the public surface is a single port.

### D-008 Compose scope for Phase 0

Compose starts `db`, `api`, `web` and `nginx`. RabbitMQ, the worker and the FastAPI service are
added in Phases 5 and 6, because nothing in Phase 0 talks to them and empty idle containers would
only slow the first run.

*Cost:* the spec's full first-run topology is not complete until Phase 5. The gate for Phase 0 is
"one command starts the app; both health endpoints work", which this satisfies.

### D-009 One-time `setup` container in Phase 0

The first full-stack run failed readiness with `Failed to open the explicitly specified database
'AdPilot'` (SQL error 18456, state 38): the server was up, but no application database existed yet,
because schema creation is Phase 1 work.

Rather than let readiness pass on a database that does not exist, Compose gained a `setup` service
that runs `IF DB_ID('AdPilot') IS NULL CREATE DATABASE AdPilot;` under the SA login and exits, and the
API waits on `service_completed_successfully`. Phase 1 replaces the body of that service with EF Core
migrations under the separate migration login, keeping the same ordering contract.

*Rejected:* letting `/health/ready` skip the database until Phase 1 — that would make the readiness
probe lie about the state of the system.

*Cost:* SA credentials reach one short-lived container. That container must not grow into the runtime
path, and its grants get narrowed in Phase 1.

### D-010 Local container runtime: Colima instead of Docker Desktop

The machine had no container runtime. Docker Desktop requires an admin install and a GUI, so the
stack was verified with Colima (a user-level Linux VM) plus the Homebrew Docker CLI. Rosetta is
enabled because `mcr.microsoft.com/mssql/server:2022-latest` is amd64-only.

Commands used:

```bash
brew install colima docker docker-compose
colima start --vm-type vz --vz-rosetta --cpu 4 --memory 8 --disk 60
export DOCKER_HOST="unix://$HOME/.colima/default/docker.sock"
export DOCKER_CONFIG="$PWD/.docker"   # finds the compose plugin without editing ~/.docker
docker compose up --build -d
```

*Cost:* SQL Server runs under emulation, so it is slower than on an x86 host and the SQL performance
lab in Phase 8 must report this machine as its hardware baseline rather than pretending otherwise.
A reviewer with Docker Desktop does not need Colima.

### D-011 Two database logins, least privilege (decided, implemented in Phase 1)

`adpilot_app` for the API and worker, `adpilot_migrator` for migrations and RLS policy DDL. `sa` is
used **only** by the one-time setup container for initial database, login and grant creation, and
never by the API, the worker or any runtime path.

Rules the Phase 1 implementation must satisfy, and prove:

1. Do not assume `db_ddladmin` is sufficient — test what migrations and RLS policy creation actually
   need, then grant exactly that, not a role that looks close enough.
2. `adpilot_app` must be unable to create, alter or drop schema objects and unable to alter Security
   Policies. Attempt it in a test and expect a permission error.
3. `adpilot_app` may read `AuditLogs` and insert audit rows, nothing more.
4. Migrations, tenant-aware seeding (`SESSION_CONTEXT` per tenant) and RLS policy creation are tested
   under their own login.

*Cost:* two logins to provision and rotate, and every new table needs an explicit grant in a
migration. That friction is the point: a missing grant fails loudly in CI instead of quietly working
with owner rights.

### D-012 Phase 3 stays local (decided)

No demo server. Phase 3 is reported as **CI with a locally tested rollback script**, and only once
both the failing-build block and the unhealthy-release rollback actually pass locally. It is never
described as continuous delivery.

### D-013 Keep Colima, document emulation and hardware (decided)

Colima stays as this machine's container runtime. Phase 8 performance numbers must state the
hardware *and* the emulation: macOS 26.1 on Apple Silicon, Colima VM with `vz-rosetta`, SQL Server
2022 running under amd64 emulation, 4 vCPU / 8 GB of the VM. Results from this machine are not
comparable to native x86 without saying so.

### D-014 Bun is the frontend package manager (decided)

`bun` only — `web/bun.lock` is the single lock file, installed with `--frozen-lockfile` in the image
build. No npm, yarn or pnpm lock files are added; a contributor using another manager gets different
resolutions and a broken build.

### D-015 RabbitMQ, the worker and Python are deferred (recorded)

Deferred on purpose, not forgotten: RabbitMQ broker plus worker and retry/dead-letter queues to Phase
5, the Python FastAPI attribution service and its pytest suite to Phase 6, and ELK (behind
`--profile observability`) to Phase 7. Until then `compose.yaml` runs `db`, `setup`, `api`, `web`,
`nginx`, and the API has no queue or Python dependency.

## W2–W6 Decisions

### D-016 ErrorHandlingMiddleware re-sets correlation ID after Clear()

`CorrelationIdMiddleware` sets `X-Correlation-ID` on the response. `ErrorHandlingMiddleware` calls
`context.Response.Clear()`, which clears headers. Problem Details responses (404, 422, 409, 500) were
losing the correlation ID header, so `Errors_are_correlation_tagged_problem_details` failed at the
`X-Correlation-Id` header assertion.

Fix: re-set `context.Response.Headers[CorrelationIdMiddleware.Header]` after `Clear()` in
`ErrorHandlingMiddleware.WriteAsync`. Also switched from `WriteAsJsonAsync` to manual
`JsonSerializer.Serialize` + `WriteAsync` so the `application/problem+json` Content-Type is not
overridden by content negotiation.

*Rejected:* suppress `Clear()`. The middleware must replace any in-flight response body.

### D-017 Spend key mismatch returns 422, not 409 (per SPEC.md §5 item 3)

SPEC.md line 225: "Same campaign and payload returns the original result. Anything different returns 422."
Line 226: "For a new request, require Active status and `Spent + Amount <= Budget`; otherwise return 409."

The original implementation returned 409 for both key mismatches and budget exceeded. Corrected:
key mismatch (different amount or different campaign) → 422 Problem Details; budget exceeded → 409.

`AppException.Unprocessable` gained an optional `field` parameter (like `Validation`) so the error
names the `idempotencyKey` field.

### D-018 BDD tests use a shared fixture with BeforeTestRun setup

Reqnroll step definitions receive `ApiFixture` via constructor injection, but Reqnroll's DI does not
manage xUnit `ICollectionFixture` lifecycle (no `InitializeAsync` call). The `ApiFixture` requires
`InitializeAsync()` to start the SQL Server container, provision the database, run migrations and seed
data.

Fix: a `[BeforeTestRun]` hook in `BddSetup` creates and initializes one `ApiFixture` for the test
run; step definitions use `BddSetup.Fixture`. The fixture is shared across all BDD scenarios, matching
the integration tests' collection fixture behavior. Each BDD scenario uses a unique idempotency key
(`bdd-retry-{Guid}`) to avoid cross-scenario key collisions.

### D-019 BDD project references IntegrationTests for shared fixture

The BDD project needs `ApiFixture` (Testcontainers + WebApplicationFactory setup) which lives in
`AdPilot.IntegrationTests`. Added a project reference from `AdPilot.BddTests` to
`AdPilot.IntegrationTests`. Both are test projects; this is acceptable because they share the same
test infrastructure and the reference does not create a circular dependency (BDD → IntegrationTests →
API/Domain/Application/Infrastructure).

*Cost:* the BDD project transitively pulls in the integration test dependencies. Kept minimal by
referencing only the fixture project, not duplicating setup code.

### D-020 CreatedAtAction retained for spend 201 response

The spend controller returns `CreatedAtAction(nameof(RecordSpend), new { id }, result)` for new
entries. This gives a proper `Location` header pointing to the spend endpoint for the campaign. The
previous `StatusCode(201, result)` did not set `Location`.

*Rejected:* reverting to `StatusCode(201)`. The `Location` header is useful for clients that want to
retrieve the created entry.

## Open decisions

1. **RLS seeding path.** The setup container must set `SESSION_CONTEXT` per tenant while seeding RLS
   tables. Needs a documented, tested helper rather than ad-hoc SQL. Decided in shape, unimplemented.

## Phase 0 verification log

Every line below is copied from a command that was run, not estimated.

| Check | Command | Result |
| --- | --- | --- |
| API builds | `dotnet build -c Release` | Build succeeded, 0 warnings, 0 errors |
| Web typecheck + build | `bun run build` | `vue-tsc --noEmit` clean, 1753 modules transformed, built in 303 ms |
| Readiness without any database | `curl -i /health/ready` (API run standalone) | `HTTP 503`, `database` = Unhealthy, \"Connection string 'Default' is not configured.\" |
| One command starts the stack | `docker compose up --build -d` | `setup` exited 0; `api` healthy; `db` healthy; `web` up; `nginx` up |
| Liveness through nginx | `curl -i 127.0.0.1:8080/health/live` | `HTTP 200`, `{\"status\":\"Healthy\",\"totalDurationMs\":0.1,\"checks\":[]}` |
| Readiness through nginx | `curl -i 127.0.0.1:8080/health/ready` | `HTTP 200`, `database` = Healthy, \"SQL Server reachable.\", 437.7 ms |
| Readiness while the database was missing | `curl -i 127.0.0.1:8080/health/ready` | `HTTP 503`, `database` = Unhealthy, \"SQL Server unreachable.\" (cause found in the DB log: 18456 state 38) |
| Correlation header | `curl -D` on `/health/live` | `X-Correlation-ID: d328cf20c1c4886cf54e281178dc752d` |
| Web app through nginx | `curl 127.0.0.1:8080/` | `HTTP 200`, `<title>AdPilot — Campaign and analytics</title>` |
| SPA deep link | `curl 127.0.0.1:8080/campaigns` | `HTTP 200`, history-mode fallback |
| Built asset delivery | `curl /assets/index-*.js` | `HTTP 200 application/javascript` |
| Swagger UI | `curl -o /dev/null -w %{http_code} /swagger/index.html` | `HTTP 200` |
| Setup idempotency | `docker compose run --rm setup` | exit 0; `sys.databases` still lists exactly one `AdPilot` |

Not checked in Phase 0: browser click-through of the shell (only HTTP responses, one accessibility
tree read and the build were verified), accessibility audit, and any behaviour of screens that
arrive in later phases.

### Phase 0 completion checks (re-verified from a fresh clone)

| Check | Command | Result |
| --- | --- | --- |
| Stop without deleting data | `docker compose stop` | all containers `Exited`, volume `adpilot_db-data` still listed |
| Fresh clone from committed state | `git clone . .fresh-clone` | 13 entries, no `.env`, no `.dotnet`, no `node_modules` |
| README-only startup, first attempt | `docker compose up --build -d` | **failed**: `unknown flag: --build` — Compose plugin not discoverable |
| README-only startup after the fix | `ADPILOT_HTTP_PORT=8081 docker compose -p adpilot-verify up --build -d` | `setup` exited 0, `db` healthy, `api` healthy, `web` up, `nginx` up |
| Separate project and empty volume | `docker volume ls` | `adpilot-verify_db-data` created alongside `adpilot_db-data`; no data shared |
| Fresh clone liveness | `curl :8081/health/live` | `HTTP 200`, 0.7 ms |
| Fresh clone readiness | `curl :8081/health/ready` | `HTTP 200`, `database` Healthy, 3339.8 ms (cold SQL Server) |
| Fresh clone web app | `curl :8081/` | `HTTP 200` |
| Database stopped | `docker compose -p adpilot-verify stop db` | — |
| Liveness with DB down | `curl :8081/health/live` | `HTTP 200`, 0.9 ms — never touches the database |
| Readiness with DB down | `curl :8081/health/ready` | `HTTP 503`, `database` Unhealthy, 2695.7 ms |
| Database restarted | `docker compose -p adpilot-verify start db` | ready `HTTP 200` again after ~40 s |
| API never restarted | `docker inspect -f '{{.State.StartedAt}}'` | identical before/after (`2026-11-28T19:47:29.591246918Z`), `RestartCount=0` |
| Original stack restored with data | `docker compose start` + `sys.databases` | `AdPilot` database still present, ready `HTTP 200` |
| `.env` ignored and untracked | `git check-ignore -v .env`, `git ls-files --error-unmatch .env` | ignored by `.gitignore:21`; never tracked |
| `.env.example` placeholders only | `cat .env.example` | only `ChangeMe_Local_Only_*` placeholders, no real credentials |
| Secrets in history | `git log --all -p` filtered for password/secret/token/private key | only placeholder values and documentation prose; no credentials |
| Lock files committed | `git ls-files` | `web/bun.lock`, `src/AdPilot.Api/packages.lock.json` (added in this check) |
| SPEC fidelity | phrase-coverage script vs the original export | 221 sentences, 0 missing words; only the flattened API-endpoint table and the two diagrams are not literal text |

**Database login used by the API: `adpilot_app`.** (Replaced from `sa` in W2.)

## Five likely interview questions

**1. Why does the readiness probe check the database while the liveness probe does not?**
Liveness answers "is this process healthy enough to keep running". If it depended on SQL Server, a
database blip would make an orchestrator kill and restart a perfectly good API, and a restart storm
would follow a database outage. Readiness answers "should traffic reach this instance now", which
*does* depend on the database, so the container is taken out of rotation instead of being restarted.

**2. Where does the tenant come from, and why does that matter?**
From the verified access token (or API key), never from a tenant id in the URL, body or query. If the
client chose the tenant, any authenticated user could read another agency's data by editing a
payload. The server builds a tenant context from the identity, an EF Core interceptor writes it to
`SESSION_CONTEXT`, and SQL Server RLS enforces it again at the database — three layers, because a
forgotten `WHERE` clause must not become a data breach.

**3. Why is the design token file a CSS `@theme` block?**
Tokens are the contract between design and code: `--color-brand` generates `bg-brand`/`text-brand`
and is also readable from hand-written CSS (charts, tooltips). One file changes the whole product,
and there is no second copy of the palette in a JS config.

**4. What would break first if this ran on a slow machine or a real network?**
The readiness probe's 3-second connect timeout: with a cold SQL Server container, the probe fails
until the database finishes starting, which is why Compose uses `condition: service_healthy` rather
than `depends_on` alone. The second thing is the single nginx hop becoming the bottleneck under load,
which the Phase 8 k6 test measures instead of guessing.

**5. Why pin TypeScript to 5.9.3 when 7.0.2 is current?**
Because `vue-tsc` — the component type checker Vue requires — resolves `typescript/lib/tsc`, which
TypeScript 7 removed from its package exports, so the checker cannot start. Running a toolchain that
cannot check `.vue` files would mean shipping unverified components. The pinned version is the newest
one whose peer contract actually holds; the upgrade is tracked as a revisit item.
