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
| W2 CI and schema | not started | — |
| W3 Auth and isolation | not started | — |
| W4 Admin | not started | — |
| W5 Campaigns | not started | — |
| W6 Spend | not started | — |
| W7 Queue | not started | — |
| W8 Worker | not started | — |
| W9 Attribution | not started | — |
| W10 Dashboard | not started | — |
| W11 Assistant | not started (offline Guided mode is the target; model mode stays off) | — |
| W12 Tracing | not started | — |
| W13 Evidence | not started | — |
| W14 Delivery | not started | — |
| W15 Release check | not started | — |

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
- **API still connects as `sa`** — Phase 0 placeholder. W2/W3 replace it with `adpilot_app`.
- Concurrency and load numbers will come from this emulated SQL Server, so they are not comparable
  to native x86.

## Next action

W2 — CI and schema: test projects (xUnit, Reqnroll, Testcontainers), a basic workflow plus local
equivalent run, domain entities, migrations as `adpilot_migrator`, constraints and indexes, and the
two logins. Exit check: an empty database migrates, a rerun is safe, and `adpilot_app` cannot alter
the schema.
