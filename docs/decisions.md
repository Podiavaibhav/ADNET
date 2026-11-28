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

## Open decisions

1. **Least-privilege app login and migration login** (Phase 1). The spec requires the app login to
   be unable to change schema or security policies, and migrations to run under a separate login,
   but does not name them. Plan: `adpilot_app` (db_datareader/writer plus EXECUTE, RLS-enforced) and
   `adpilot_migrator` (ddl_admin), provisioned by the one-time setup container.
2. **Demo server for Phase 3.** No server is provisioned. Until one is approved, Phase 3 is reported
   as "CI with a locally tested rollback script", never as continuous delivery.
3. **RLS seeding path.** The setup container must set `SESSION_CONTEXT` per tenant while seeding RLS
   tables. Needs a documented, tested helper rather than ad-hoc SQL.

## Phase 0 verification log

Every line below is copied from a command that was run, not estimated.

| Check | Command | Result |
| --- | --- | --- |
| API builds | `dotnet build -c Release` | Build succeeded, 0 warnings, 0 errors |
| Web typecheck + build | `bun run build` | `vue-tsc --noEmit` clean, 1753 modules transformed, built in 303 ms |
| Readiness without any database | `curl -i /health/ready` (API run standalone) | `HTTP 503`, `database` = Unhealthy, "Connection string 'Default' is not configured." |
| One command starts the stack | `docker compose up --build -d` | `setup` exited 0; `api` healthy; `db` healthy; `web` up; `nginx` up |
| Liveness through nginx | `curl -i 127.0.0.1:8080/health/live` | `HTTP 200`, `{"status":"Healthy","totalDurationMs":0.1,"checks":[]}` |
| Readiness through nginx | `curl -i 127.0.0.1:8080/health/ready` | `HTTP 200`, `database` = Healthy, "SQL Server reachable.", 437.7 ms |
| Readiness while the database was missing | `curl -i 127.0.0.1:8080/health/ready` | `HTTP 503`, `database` = Unhealthy, "SQL Server unreachable." (cause found in the DB log: 18456 state 38) |
| Correlation header | `curl -D` on `/health/live` | `X-Correlation-ID: d328cf20c1c4886cf54e281178dc752d` |
| Web app through nginx | `curl 127.0.0.1:8080/` | `HTTP 200`, `<title>AdPilot — Campaign and analytics</title>` |
| SPA deep link | `curl 127.0.0.1:8080/campaigns` | `HTTP 200`, history-mode fallback |
| Built asset delivery | `curl /assets/index-*.js` | `HTTP 200 application/javascript` |
| Swagger UI | `curl -o /dev/null -w %{http_code} /swagger/index.html` | `HTTP 200` |
| Setup idempotency | `docker compose run --rm setup` | exit 0; `sys.databases` still lists exactly one `AdPilot` |

Not checked in Phase 0: browser click-through of the shell (only HTTP responses and the build were
verified), accessibility audit, and any behaviour of screens that arrive in later phases.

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
