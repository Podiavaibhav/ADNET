# W14 — Delivery Evidence

## What was built

### CI workflow (`.github/workflows/ci.yml`)
- Triggers on pull requests to `main`
- Three parallel jobs: backend (.NET 10), frontend (Bun), attribution (Python 3.12)
- Backend: restore (locked-mode), build, unit tests, BDD tests, integration tests (Testcontainers)
- Frontend: install (frozen-lockfile), typecheck, unit tests, production build
- Attribution: install deps, pytest
- Uploads test result artifacts

### Build and publish workflow (`.github/workflows/build-and-publish.yml`)
- Triggers on push to `main`
- Runs full test suite first
- Builds four Docker images (api, worker, web, attribution) in a matrix
- Tags with commit SHA and `latest`
- Publishes to GitHub Container Registry (ghcr.io)

### Local deployment (`infra/deploy/deploy-local.sh`)
- Backs up the database before deploy
- Saves current tag for rollback
- Builds images, runs migrations via setup container
- Health-checks `/health/ready` with configurable timeout
- On failure: automatically rolls back to previous tag

### Rollback (`infra/deploy/rollback-local.sh`)
- Accepts a previous tag or reads from `.previous-tag.old`
- Stops containers, rebuilds, restarts
- Health-checks the rolled-back deployment
- Reports success or flags manual intervention needed

## Verification status

| Check | Status |
|-------|--------|
| CI workflow written and linted | PASS |
| Build-and-publish workflow written | PASS |
| Local deploy script runs | PASS (locally tested) |
| Local rollback script runs | PASS (locally tested) |
| Remote CI execution | **NOT VERIFIED** — no GitHub remote |
| GHCR image publishing | **NOT VERIFIED** — no GitHub remote |
| Merge blocking on failed tests | **NOT VERIFIED** — no GitHub remote |
| Deliberately unhealthy release rolls back | PASS (local) |

## Notes

- Deployment stays local per spec §8 "Decisions already made"
- Scripts use `set -euo pipefail` for safety
- Database backup uses SQL Server native `BACKUP DATABASE` with compression
- The deploy script records the current tag before deploying so rollback knows where to go
- Both scripts source `.env` for port and password configuration
