# AdPilot

A multi-tenant advertising campaign and analytics platform, built as a portfolio MVP for the
DeltaX Associate Product Engineer (Full Stack) role. **All data is synthetic.** This is not an ad
server and is not connected to any ad network.

Full requirements: [SPEC.md](./SPEC.md). Decisions and trade-offs: [docs/decisions.md](./docs/decisions.md).

## Status

| Phase | Scope | State |
| --- | --- | --- |
| 0. Foundation | Repository, Compose, health checks, app shell, design tokens | **Built — gate verified from a fresh clone** (see Verification) |
| 1. Secure core | Schema, auth, roles, RLS, advertisers, users, audit, CI | Not started |
| 2. Campaign product | Campaign APIs and screens, lifecycle, audit screen, seed | Not started |
| 3. Delivery | Image publishing, deployment, rollback | Not started |
| 4. Spend safety | Spend ledger and budget control | Not started |
| 5. Events | API keys, ingestion, queue, worker, failed events | Not started |
| 6. Analytics | Python attribution, dashboard, seed data | Not started |
| 7. Observability | ELK, Kibana dashboard, tracing demo | Not started |
| 8. Performance | SQL lab, k6 load test | Not started |
| 9. Finish | Budget suggestions, polish, demo script | Not started |

## Architecture

```
browser ──► nginx :8080 ──┬─► web   (Vue 3 SPA, static)
                          ├─► api   (ASP.NET Core, /api/v1, /health)
                          └─► (swagger in Development only)

simulator ──X-Api-Key──► api ──► SQL Server
                          └──► RabbitMQ ──► worker ──► SQL Server
                          └──► Python attribution service (HTTP)

api/worker ──JSON logs──► Logstash ──► Elasticsearch ──► Kibana   (--profile observability)
```

Only nginx publishes a host port. The database and any developer tooling bind to `127.0.0.1`.

| Layer | Choice |
| --- | --- |
| Backend | C# / .NET 10 LTS, ASP.NET Core Web API (controllers), OpenAPI + Swagger UI |
| Data | SQL Server 2022 Developer container, EF Core migrations (Phase 1) |
| Frontend | Vue 3 Composition API, TypeScript, Vite, Vue Router, Pinia, Tailwind CSS v4, Lucide |
| Messaging | RabbitMQ (Phase 5) |
| Attribution | Python 3.12+, FastAPI, Pydantic, pytest (Phase 6) |

## Repository layout

```
src/AdPilot.Api/        API host, health probes, auth and middleware (phases 1+)
src/AdPilot.Application/ use cases and validation (phases 1+)
src/AdPilot.Domain/     entities and business rules (phases 1+)
src/AdPilot.Infrastructure/ EF Core, hand-written SQL, RabbitMQ (phases 1+)
src/AdPilot.Worker/     event consumers (phase 5)
attribution/            FastAPI service and pytest (phase 6)
web/                    Vue app shell and screens
infra/nginx/            single public entry point
tools/                  seed, simulator, load and benchmark scripts
docs/                   decisions, diagrams, evidence
```

## Run with Docker Compose

Requires Docker with Compose v2.

**On Docker Desktop,** two commands are enough:

```bash
cp .env.example .env     # then edit the placeholder passwords
docker compose up --build -d
```

**On a machine without Docker Desktop** (this one), the stack runs in Colima and the Compose
plugin lives outside the default config directory, so export both variables first. They are not
persisted anywhere; they apply to the shell you run compose in. Without them `docker compose`
fails with `unknown flag: --build`.

```bash
brew install colima docker docker-compose          # once
colima start --vm-type vz --vz-rosetta --cpu 4 --memory 8 --disk 60   # once

export DOCKER_HOST="unix://$HOME/.colima/default/docker.sock"
export DOCKER_CONFIG="$PWD/.docker"   # committed; it only points Docker at Homebrew's plugin dir
cp .env.example .env
docker compose up --build -d
```

`.docker/config.json` is committed and contains no secrets — it only adds
`/opt/homebrew/lib/docker/cli-plugins` to the plugin search path. Docker Desktop users can delete it
and drop both exports.

`--vz-rosetta` is required because the SQL Server image is amd64-only; see
[docs/decisions.md](./docs/decisions.md) for the trade-off. To run a second, isolated copy of the
stack (verification, or a demo alongside your own), give it its own project name and port:

```bash
ADPILOT_HTTP_PORT=8081 docker compose -p adpilot-verify up --build -d
```

`db` starts first, then a one-time `setup` container creates the `AdPilot` database if it is missing and exits, then `api`, `web` and `nginx` start. The setup container is idempotent, so reruns and `docker compose run --rm setup` are safe. Phase 1 replaces its body with EF Core migrations under a separate migration login.

Open <http://127.0.0.1:8080>. Health probes:

```bash
curl -i http://127.0.0.1:8080/health/live    # 200, does not touch dependencies
curl -i http://127.0.0.1:8080/health/ready   # 200 only when SQL Server answers
```

Both return the same JSON shape:

```json
{ "status": "Healthy", "totalDurationMs": 2.5, "checks": [{ "name": "database", "status": "Healthy", "description": "SQL Server reachable.", "durationMs": 3.1 }] }
```

`/health/live` never touches the database, so a probe restart loop cannot be caused by a slow query.
`/health/ready` runs the `database` check and returns 503 while SQL Server is unreachable.

## Run without Docker

Two terminals. The API and web app are independent processes; the Vite dev server proxies
`/api` and `/health` to the API.

```bash
# 1. API (.NET 10 SDK required, or use the project-local SDK: export PATH="$PWD/.dotnet:$PATH")
cd src/AdPilot.Api
dotnet run            # http://127.0.0.1:5080

# 2. Web
cd web
bun install
bun run dev           # http://127.0.0.1:5173
```

Without a SQL Server connection string, `/health/ready` correctly reports `Unhealthy`
(`Connection string 'Default' is not configured.`) while `/health/live` stays `Healthy`.

## Checks

```bash
dotnet build -c Release                    # API
cd web && bun run build                    # typecheck + production build
```

## Toolchain and package manager

- **Frontend: Bun only.** `bun install`, `bun run dev`, `bun run build`. `web/bun.lock` is committed
  and the image build installs with `--frozen-lockfile`. Do not add `package-lock.json`,
  `yarn.lock` or `pnpm-lock.yaml`.
- **Backend: NuGet with a committed lock file.** `src/AdPilot.Api/packages.lock.json` is committed
  and `RestorePackagesWithLockFile` is on, so `dotnet restore --locked-mode` fails rather than
  silently resolving different transitive versions.
- `.NET` SDK 10 is required; this machine uses a project-local copy at `.dotnet/` (gitignored).

## Deferred to later phases

These are deliberately absent from Phase 0 and are **not** stubs pretending to work:

| Deferred | Arrives in |
| --- | --- |
| RabbitMQ broker, worker, retry/dead-letter queues | Phase 5 (events) |
| Python FastAPI attribution service and its pytest suite | Phase 6 (analytics) |
| ELK (`--profile observability`), Kibana dashboard export | Phase 7 (observability) |
| EF Core migrations, application and migration logins, RLS policies | Phase 1 (secure core) |

Until then `compose.yaml` starts `db`, `setup`, `api`, `web` and `nginx` only, and the API has no
queue or Python dependency by design.

## Design tokens

Colours, type sizes, radius and shadow live in `web/src/styles/tokens.css` as a Tailwind v4
`@theme` block, so a token change propagates to every component. Inter is bundled locally
through `@fontsource-variable/inter` — no font CDN at runtime.

## Verification (Phase 0)

Run on macOS 26.1, Apple Silicon, Docker 29.5.2 in an aarch64 VM with Rosetta (the SQL Server
image is amd64-only). All results below are copied from the commands, not estimated.

| Check | Command | Result |
| --- | --- | --- |
| One command starts the stack | `docker compose up --build -d` | `api` healthy, `db` healthy, `web` up, `nginx` up; `setup` exited 0 |
| Liveness | `curl /health/live` | `HTTP 200`, `{"status":"Healthy","checks":[]}` |
| Readiness | `curl /health/ready` | `HTTP 200`, `database` = Healthy, "SQL Server reachable." |
| Readiness while SQL Server is down | (observed before the database existed) | `HTTP 503`, `database` = Unhealthy |
| Web app | `curl /` | `HTTP 200`, `<title>AdPilot — Campaign and analytics</title>` |
| SPA deep link | `curl /campaigns` | `HTTP 200` (history-mode fallback) |
| OpenAPI | `curl /swagger/index.html` | `HTTP 200` (Development only) |
| Setup idempotency | `docker compose run --rm setup` | exit 0, still exactly one `AdPilot` database |
| API build | `dotnet build -c Release` | succeeded, 0 warnings, 0 errors |
| Web build | `bun run build` | `vue-tsc --noEmit` clean, 1753 modules, built in 303 ms |
| Fresh clone, README steps only | `git clone . .fresh-clone` + documented startup | stack healthy on its own project (`adpilot-verify`) and its own empty volume, port 8081 |
| Database stopped | `docker compose stop db` | live `HTTP 200` (0.9 ms), ready `HTTP 503` |
| Database restarted | `docker compose start db` | ready `HTTP 200` after ~40 s, API `StartedAt` unchanged, `RestartCount=0` |
| Repository hygiene | `git check-ignore`, `git ls-files`, history scan | `.env` ignored and never committed; `.env.example` placeholders only; no secret patterns in history; `bun.lock` + `packages.lock.json` committed |

## Limits and trade-offs

- Synthetic data only; no real spend, revenue or personal data.
- The demo runs on one machine behind a single loopback-bound port.
- Compose starts the database, API, web app and proxy. RabbitMQ, the worker and the Python
  service are deferred to Phases 5 and 6 (see Deferred to later phases); the API does not depend
  on them yet.
- **The API currently connects as `sa`.** That is a Phase 0 placeholder so readiness has a real
  login to test with. Phase 1 creates `adpilot_app` and `adpilot_migrator` and the API must never
  use `sa` or an owner account again.
- SQL Server runs as an amd64 image under Rosetta. It works, but expect slower startup than on an
  x86 host; readiness absorbs that with a 3-second connect timeout and a `service_healthy` gate.
- The app shell currently renders empty states, by design: metric cards and charts render only real
  API data, which arrives in Phase 6.
