# AdPilot MVP Build Specification

Nov 28, 2026 · @Vaibhav Deep Singh

## 1. Goal, scope and agent rules

Build AdPilot, a multi-tenant advertising campaign and analytics platform, as a working demo for the DeltaX Associate Product Engineer (Full Stack) role. It uses synthetic data only. It is a portfolio MVP, not a production ad server.

### Rules for the coding agent

1. Read this whole spec first. Then propose a plan for Phase 0 only.
2. Build one phase at a time, in the order in section 7. Stop at each gate and report what passed, what failed and what is unfinished.
3. Never invent test results, benchmarks, coverage or deployment status. Report only output from commands you ran.
4. Do not weaken, skip or delete a test to make a build pass.
5. Use the latest compatible stable packages. Check official documentation, pin versions and commit lock files.
6. Never commit secrets. Commit `.env.example` with placeholders.
7. Ask before changing the stack, security rules or business rules, using paid services or deploying outside the local machine.
8. After each phase, update the README and `docs/decisions.md`. Explain key files, request flow, trade-offs and five likely interview questions with answers.
9. Make small commits with clear messages. Do not rewrite history to fake a development timeline.

### Priority by relevance to the job

| Priority | Work | Job requirement shown |
| --- | --- | --- |
| P0 | Campaign product, REST APIs, tenant isolation | C#, Vue.js, MS SQL Server, SQL, REST, multi-tenancy |
| P0 | BDD and CI | BDD, continuous integration, tested code |
| P0 | Track work as a GitHub Projects backlog with short sprints. | This is solo Agile practice, not team Scrum experience. |
| P1 | Deployment with health check and rollback | Continuous delivery, lifecycle ownership |
| P1 | Event processing and attribution | Python, advertising domain |
| P1 | Safe budget control | Advertising domain, reliability |
| P2 | ELK and failure tracing | ELK, debugging |
| P2 | Reporting performance lab | SQL depth |
| P3 | Budget suggestions | Advertising optimisation (optional) |

### Out of scope

Real ad network integrations, real payments, real personal data, ad bidding, machine learning models, microservices beyond those listed, Kubernetes, multiple currencies, self-service signup and a platform super-admin.

## 2. Tech stack and architecture

Use a modular monolith for the API, plus one worker and one small Python service.

### Connections

- The browser calls the API through Nginx.
- The simulator posts events to the API with an API key.
- The API reads and writes SQL Server, publishes events to RabbitMQ and calls Python over HTTP.
- The worker consumes from RabbitMQ and writes to SQL Server.
- The API and worker send logs to Logstash, then Elasticsearch and Kibana.

### AdPilot architecture

| Area | Choice |
| --- | --- |
| Backend | C#, .NET 10 LTS, ASP.NET Core Web API with controllers, OpenAPI with Swagger UI |
| Data | MS SQL Server 2022 Developer container, EF Core migrations, hand-written SQL where specified |
| Frontend | Vue 3 Composition API, TypeScript, Vite, Vue Router, Pinia, Tailwind CSS, Apache ECharts, Lucide icons |
| Messaging | RabbitMQ with the official .NET client |
| Attribution | Python 3.12 or later, FastAPI, Pydantic, Decimal for money, pytest |

Redis is not needed. The Python service is internal only: the API sends it journeys and saves the credits it returns.

### Repository layout

```
adpilot/
  src/AdPilot.Api/            controllers, auth, middleware
  src/AdPilot.Application/    use cases, validation
  src/AdPilot.Domain/         entities, business rules
  src/AdPilot.Infrastructure/ EF Core, SQL, RabbitMQ
  src/AdPilot.Worker/         event consumers
  attribution/                FastAPI app and pytest
  web/                        Vue app
  tests/                      Unit, Integration, Bdd
  tools/                      seed, simulator, load, benchmarks
  infra/                      compose, nginx, logstash, deploy
  docs/                       decisions, diagrams, evidence
  .github/workflows/
```

First run: `docker compose up --build` starts the database, queue, API, worker, Python service and web app. In demo mode, a one-time setup container applies migrations and inserts seed data. It uses a separate database login, sets each tenant's context when seeding RLS tables and is safe to rerun. ELK sits behind `--profile observability`, because it uses much more memory. Services wait on health checks, and the app also retries startup connections. Only the web app is public. Developer tools bind to localhost.

### Tooling

| Area | Choice |
| --- | --- |
| Tests | xUnit, Reqnroll, Testcontainers (SQL Server and RabbitMQ), Vitest, Playwright smoke test, k6 load test |
| Logging | Serilog JSON logs, Logstash, Elasticsearch, Kibana |
| Delivery | Docker Compose, Nginx, GitHub Actions, GitHub Container Registry |

## 3. Requirements and data model

Each agency is one tenant. A tenant has users and advertisers, and each advertiser has campaigns. A user belongs to one tenant.

### Roles

Functional requirements:

- **FR1 Login:** email and password using ASP.NET Core Identity hashing. Access token lasts 15 minutes and stays in memory. Refresh token is rotated, stored hashed, revocable and sent in a Secure, HttpOnly, SameSite=Strict cookie. Rate-limit login. Local HTTP demo settings must be development-only.
- **FR2 Users and advertisers:** admins create, edit and deactivate them. A viewer is linked to exactly one advertiser.
- **FR3 Campaigns:** create, view, edit, search, filter, sort and paginate. Fields are name, advertiser, channel (Search, Social, Display, Video), start date, end date, budget and status.
- **FR4 Lifecycle:** Draft to Active; Active to Paused or Completed; Paused to Active or Completed. Only drafts with no events or spend can be deleted. Completed campaigns are read-only.
- **FR5 Dashboard:** spend, impressions, clicks, CTR, CPC, attributed conversions, attributed revenue, CPA, ROAS and ROI, with filters, trends and channel comparison.
- **FR6 Audit:** record who changed what and when, with safe before and after values, in the same transaction as the change. The app offers no edit or delete for audit rows.

| Action | Agency Admin | Campaign Manager | Advertiser Viewer |
| --- | --- | --- | --- |
| Manage users and API keys | Yes | No | No |
| Create and edit advertisers | Yes | No | No |
| Create and edit campaigns | Yes | Yes | No |
| Record spend, recalculate attribution, retry failed events | Yes | Yes | No |
| View dashboard and campaigns | All in tenant | All in tenant | Own advertiser only |
| View audit log | Yes | No | No |
| View failed events | Yes | Yes | No |

### Business rules

- Use `decimal(18,2)` for money in INR.
- Budget must be positive and never below recorded spend.
- End date cannot precede start date.
- Store times in UTC. Daily totals use UTC dates, and the UI labels this.
- Campaign edits use `rowversion`. A stale edit returns 409.
- CTR = clicks / impressions.
- CPC = spend / clicks.
- CPA = spend / attributed conversions.
- ROAS = revenue / spend.
- ROI = (revenue − spend) / spend.
- A zero denominator returns null and displays as a dash.
- CTR and ROI display as percentages.
- Spend comes only from the spend ledger.
- Revenue comes only from conversion events.

### Data model

| Table | Main fields | Key rules | RLS |
| --- | --- | --- | --- |
| Tenants | Id, Name | No | No |
| Users | Id, TenantId, AdvertiserId, Email, PasswordHash, Role, IsActive | Unique email | No: needed before login |
| RefreshTokens | Id, UserId, TokenHash, ExpiresAt, RevokedAt | Unique hash | No: auth only |
| ApiKeys | Id, TenantId, Prefix, KeyHash, RevokedAt | Show raw key once | No: needed to find tenant |
| Advertisers | Id, TenantId, Name | Unique name per tenant | Yes |
| Campaigns | Id, TenantId, AdvertiserId, Name, Channel, Status, dates, Budget, Spent, RowVersion | Check 0 ≤ Spent ≤ Budget | Yes |
| SpendEntries | Id, TenantId, CampaignId, Amount, OccurredAt, IdempotencyKey, RequestHash | Unique TenantId + key | Yes |
| AdEvents | Id, TenantId, EventId, Type, AdvertiserId, CampaignId, UserRef, Revenue, OccurredAt, PayloadHash | Unique TenantId + EventId | Yes |
| DailyCampaignStats | TenantId, CampaignId, Date, Impressions, Clicks | Unique per campaign and date | Yes |
| AttributionCredits | TenantId, ConversionId, TouchId, CampaignId, Model, Fraction, Revenue | Unique conversion, model, touch | Yes |
| AttributionRuns | Id, TenantId, AdvertiserId, range, Status, CompletedAt | | Yes |
| FailedEvents | Id, TenantId, EventId, Payload, Reason, Attempts, Status | | Yes |
| AuditLogs | Id, TenantId, ActorId, Action, Entity, EntityId, Changes, At | | Yes |

Use composite foreign keys that include `TenantId`, so a row cannot reference another tenant's record. Add unique parent keys to support them. The same applies to a campaign's advertiser and an event's campaign. Conversion events have an advertiser but no campaign. Tables without RLS must only be reached through narrow, tested repository methods.

## 4. Core flows and API

The server decides the tenant from the verified token or API key, never from a tenant ID sent by the client.

### Authenticated request

1. Validate the token and check that the user is still active.
2. Build a tenant context from the verified identity.
3. An EF Core connection interceptor sets SQL Server `SESSION_CONTEXT` each time a connection opens.
4. Check the role. For viewers, also filter by their advertiser.
5. Validate input, run the use case and save the change with its audit entry.
6. Return a DTO.

Use 404 for records outside the user's scope, 403 for a forbidden action and Problem Details for errors.

### Event processing

1. The client posts 1 to 500 events with `X-Api-Key`. Each has `eventId`, `type` (impression, click, conversion), `advertiserId`, `occurredAt` and a synthetic `userRef`. Impressions and clicks need `campaignId`. Conversions need non-negative `revenue`.
2. The API validates the batch shape and rejects an invalid batch with 400. It publishes one persistent message per event with tenant ID and correlation ID.
3. Use durable quorum queues and publisher confirms. Return 202 only after every message is confirmed and routed. Otherwise return 503; resending the batch is safe because the worker removes duplicates.
4. The worker uses manual acknowledgements and sets the SQL tenant context for each message.
5. It accepts owned campaigns in any status, so late events are kept. In one transaction, it checks advertiser and campaign ownership, inserts the event and updates daily totals. Make the total update safe under concurrency.
6. It acknowledges only after commit. A duplicate with the same payload is acknowledged and ignored. A reused ID with a different payload keeps the first and records a failure.
7. Temporary errors go to a delayed retry queue, for at most five attempts, then the dead-letter queue. Permanent errors go there directly. Acknowledge the original only after the retry or dead-letter publish is confirmed.
8. A dead-letter consumer saves each item to `FailedEvents` once. If the database is down, pause with backoff and keep the message unacknowledged or safely delayed. Do not requeue in a tight loop; configure and test quorum queue delivery limits so messages are not lost. The UI can retry it with the same event ID.

202 means queued, not processed. Delivery may repeat, so correct totals depend on the unique key and the single transaction.

### Attribution

1. A manager selects an advertiser and conversion date range, then chooses Recalculate.
2. For each conversion, the API finds clicks with the same tenant, advertiser and `userRef` in the previous 30 days. Include the 30-day boundary and exclude clicks at or after conversion time. Sort by time, then event ID.
3. The API sends these journeys to Python in batches. Cap a run at 10,000 conversions.
4. First-touch gives all credit to the first click. Last-touch gives it to the last. Linear splits it equally across clicks, including repeat clicks on one campaign.
5. Round money to two decimals and assign any remainder to the last click. Fractions use six decimals with the same remainder rule.
6. No eligible click means unattributed. Show that count and revenue.
7. Replace credits for the selected conversions in one transaction. A failed run keeps the old results. Allow one run per advertiser at a time.
8. The dashboard shows the selected model and last calculation time, and warns when newer events make results stale. ROAS compares revenue by conversion date with spend by spend date; explain this in a tooltip.

### REST API

Prefix all routes with `/api/v1`. Lists accept `page`, `pageSize` (maximum 100), approved sort fields and filters.

| Area | Endpoints |
| --- | --- |
| Auth | `POST /auth/login`, `/auth/refresh`, `/auth/logout`; `GET /auth/me` |
| Admin | `GET, POST /users`; `PATCH /users/{id}`; `GET, POST /api-keys`; `DELETE /api-keys/{id}` |
| Advertisers | `GET, POST /advertisers`; `PUT /advertisers/{id}` |
| Campaigns | `GET, POST /campaigns`; `GET, PUT, DELETE /campaigns/{id}`; `POST /campaigns/{id}/status` |
| Spend | `GET, POST /campaigns/{id}/spend` (POST needs `Idempotency-Key`) |
| Events | `POST /ingest/events`; `GET /failed-events`; `POST /failed-events/{id}/retry` |
| Analytics | `GET /dashboard`; `POST /attribution/runs`; `GET /attribution/results`; `GET /budget-suggestions` |
| Audit | `GET /audit-logs` |

Expose `/health/live` and `/health/ready` outside the prefix. Rate-limit ingestion and cap request size.

## 5. The five upgrades

Each upgrade counts only when its proof test passes and the evidence is saved in `docs/evidence/`.

### Upgrade 1: Database-level tenant isolation

Add an inline table-valued predicate and a security policy for every table marked RLS. Compare `TenantId` with `SESSION_CONTEXT(N'TenantId')`. Add filter predicates, plus block predicates for after insert, after update, before update and before delete. Missing context must return no rows and block writes. Set context with `sp_set_session_context` and `@read_only = 1`. Never reuse an open connection or `DbContext` across tenants. Test connection-pool reuse. Use a least-privilege app login that cannot change schema or security policies. Migrations use a separate login. Keep API checks and EF query filters too. RLS does not enforce advertiser-level viewer access.

Proof: with filters bypassed in a test, tenant A's context cannot read, insert, change or delete tenant B's rows.

### Upgrade 2: Safe budget control

1. Require `Idempotency-Key` and a positive amount.
2. Start a transaction and lock the campaign row with `UPDLOCK, ROWLOCK`.
3. Look up the key within the tenant. Same campaign and payload returns the original result. Anything different returns 422.
4. For a new request, require Active status and `Spent + Amount <= Budget`; otherwise return 409 and save nothing.
5. Update `Spent`, insert the spend entry and audit row, then commit. Budget edits must respect the same rule.
6. Retry deadlocks a limited number of times, restarting the whole transaction.

Proof: on a ₹1,000 budget, send 200 concurrent ₹10 requests with unique keys, with rate limits raised for the test. Exactly 100 succeed, 100 return budget conflicts and ledger total equals `Spent`. Separately, 50 requests sharing one key create one entry. This controls recorded demo spend. It does not claim to control a real ad network.

### Upgrade 3: Reporting performance lab

1. Generate deterministic data, starting with 1,000,000 events if the machine can handle it.
2. Choose three real report queries: daily trend, channel comparison and top campaigns.
3. Measure three stages: raw-event baseline, targeted indexes, then the `DailyCampaignStats` summary table.
4. Run under the app login with RLS on. Discard one warm-up, then take at least five runs.
5. Save scripts, hardware, data size, actual execution plans, logical reads and median times. Confirm that every stage returns the same results. Use a separate benchmark database for index changes. Use summary tables rather than indexed views, which do not fit with these RLS policies. Report storage and write costs too.

Proof: one command recreates the data and results. Report slower or unchanged queries honestly, with no preset speedup target.

### Upgrade 4: Failure tracing with ELK

Accept a valid `X-Correlation-ID` or generate one. Return it, put it in message headers and add it to Python calls and logs. Log service, correlation ID, event ID, tenant ID, route, duration, outcome and error type. Never log passwords, tokens, API keys, request bodies or `userRef`. Send JSON logs to Logstash. A logging outage must not stop the product. Commit a Kibana dashboard export for errors, API latency, processed events and failures. Keep Elastic ports private. Add a development-only fault switch that makes the worker fail for a chosen test event.

Proof: trigger the fault, find the whole path in Kibana by correlation ID, fix the cause by disabling the switch, retry and show that totals change once. A manual retry keeps the original correlation ID.

### Upgrade 5: Safer deployment

1. Pull requests run restore, build, lint, unit, BDD, integration and frontend tests.
2. A passing main build publishes images tagged with the commit SHA.
3. Deploy to one demo server with Docker Compose over SSH, only through a protected GitHub environment.
4. Back up the database, run migrations as a separate job, deploy, then check `/health/ready` and run a smoke test.
5. If checks fail, restore the previous image tags and check again. Mark the workflow failed. Database changes must work with both old and new app versions. Do not automatically reverse migrations. Use HTTPS, new secrets and no known admin password on a public demo.

Proof: show a failing test blocking deployment, and a deliberately unhealthy release rolling back. The demo server needs your approval and may cost money. Without one, describe the work as CI with a locally tested rollback script, not continuous delivery.

## 6. Front-end design

The first run should open a polished, filled product with working screens, not empty tables or placeholder pages.

**Dashboard layout:** a left sidebar (Dashboard, Campaigns, Attribution, Advertisers, Failed events, Audit log, Settings). A top filter bar for advertiser, date range, channel and attribution model. Four large cards: Spend, Revenue, ROAS and Conversions, each with change from the previous equal-length period. Below them, a smaller strip for impressions, clicks, CTR, CPC, CPA and ROI. Then a wide spend and revenue trend beside ROAS by channel, followed by a top campaigns table with name, channel, status, budget used, spend, revenue and ROAS.

### Visual system (dashboard wireframe · desktop)

| Element | Specification |
| --- | --- |
| Style | Clean light business dashboard; no gradients, glass effects or decorative animation |
| Colours | Page `#F8FAFC`, cards `#FFFFFF`, text `#0F172A`, secondary `#475569`, border `#E2E8F0`, primary `#4F46E5` |
| Status | Green, amber and red, always with a text label |
| Type | Inter, bundled locally; page title 24 px, section 16 px, body 14 px, key figure 28 px; aligned digits |
| Layout | 8 px spacing, 8 px corners, 240 px sidebar, subtle borders |
| Format | INR with Indian digit grouping, dates such as 28 Nov 2026, daily totals marked UTC |

Build shared components first: app shell, button, form field, select, date range, metric card, status badge, data table, dialog, drawer, toast, skeleton, empty state and error state. Define colours as design tokens.

### Screens in build order

| Screen | Content and behaviour |
| --- | --- |
| Login | Short product line, form and clear errors; demo account buttons only in local demo mode |
| Campaigns | Search, filters, sorting, pagination, budget progress bars, Create button |
| Campaign form | Drawer with inline validation; conflict message offers reload |
| Campaign detail | Summary, lifecycle actions, delivery chart, spend ledger and record-spend form |
| Dashboard | Layout above, using only real API data |
| Attribution | Date range, recalculate, model comparison, unattributed totals and one example journey |
| Failed events | Reason, attempts, safe details and Retry with status |
| Advertisers, Settings | Advertiser forms; admin user and API key management |
| Audit log | Filters and a readable before and after view |

### Behaviour and quality

Every data screen has loading, empty, error with retry, and success states. Keep filters in the URL. Cancel outdated requests. Confirm destructive actions and prevent double submission. Reuse the same spend key when retrying one request. Create a new key for a new action. Show only permitted menu items and actions. The API still enforces permissions. Show metric formulas in tooltips. Do not show a change percentage when the previous value is zero. Support keyboard use, visible focus, labelled fields, accessible contrast and a text summary for each chart. At 1440 px use the layout above. On tablets stack charts. At 390 px use a menu drawer, two metric columns and scrollable tables.

### Demo data

Use a fixed random seed: 2 agencies, 3 advertisers each, 4 to 6 campaigns per advertiser and 90 days of data ending on the seed date. Include every channel and status, uneven performance, multi-click journeys, unattributed conversions and one safe failed-event example. Keep ledger, budgets and totals consistent, and calculate attribution during seeding. Mark the app as synthetic demo data. Give each role a demo account with local-only passwords.

### Budget suggestions (P3)

This is rule-based, not AI. Within one advertiser, compare active campaigns with at least 100 clicks and spend above zero, using last-touch ROAS over 30 days. Skip if attribution is stale. If the lowest is below 1 and the highest above 1, suggest moving 10% of the lowest campaign's unused budget to the highest. Show the inputs, reason and a warning that past results do not predict returns. Never apply it automatically. It is a dashboard card, added last.

## 7. Build phases, tests and definition of done

Build in this order and stop after each phase. The order follows job relevance, adjusted for dependencies: tenant isolation goes in with the first schema. Each phase includes its screens, and CI starts in Phase 1 and grows with the product.

Minimum version to show: Phases 0 to 2 with passing CI. Phase 3 can use the local rollback script until you approve a server. List only completed features on your resume.

| Phase | Build | Gate to pass |
| --- | --- | --- |
| 0. Foundation | Repository, Compose, health checks, app shell, design tokens | One command starts the app; both health endpoints work |
| 1. Secure core | Schema, auth, roles, RLS (Upgrade 1), advertisers, users, audit writes, basic CI | BDD role tests and RLS tests pass in CI |
| 2. Campaign product | Campaign APIs and screens, lifecycle, audit screen, seed campaigns | Create, edit and status flow passes a browser smoke test |
| 3. Delivery | Image publishing, demo deployment and rollback (Upgrade 5) | Failed build is blocked; unhealthy release rolls back |
| 4. Spend safety | Spend ledger and budget control (Upgrade 2) | Both concurrency tests pass repeatedly |
| 5. Events | API keys, ingestion, queue, worker, failed events, simulator | Duplicates count once; retry works after restarts |
| 6. Analytics | Python attribution, dashboard, full seed data | Hand-worked journeys match and dashboard totals reconcile |
| 7. Observability | ELK, Kibana dashboard, tracing demo (Upgrade 4) | One failure traced and recovered |
| 8. Performance | SQL lab (Upgrade 3), k6 load test | Results are reproducible and saved |
| 9. Finish | Budget suggestions, visual polish, documentation, demo script | Fresh clone works by following the README |

### BDD examples

```gherkin
Scenario: Another tenant's campaign is hidden
  Given a manager from agency A
  And a campaign owned by agency B
  When the manager requests that campaign
  Then the response status is 404

Scenario: A viewer cannot create a campaign
  Given an advertiser viewer
  When the viewer submits a valid campaign
  Then the response status is 403

Scenario: A retried spend request counts once
  Given an active campaign with a budget of 1000
  When spend of 100 is sent twice with the same key
  Then the campaign spend is 100
```

### Required tests

- **Unit:** lifecycle, validation, metric formulas and zero denominators.
- **Integration:** real SQL Server and RabbitMQ; never the EF in-memory provider. Cover RLS, composite keys, stale edits, spend and event deduplication.
- **Security:** cross-tenant IDs in routes and bodies, viewer access to another advertiser, revoked keys, expired tokens and inactive users.
- **Attribution:** no click, one click, repeated campaigns, 30-day boundary, equal timestamps and a ₹100 three-way split (33.33, 33.33, 33.34).
- **Failure:** broker unavailable, database unavailable, worker restart, invalid ownership and dead-letter retry.
- **Frontend:** key components, plus Playwright for login, create campaign and open dashboard.
- **Load test:** send 100,000 unique events in batches, then resend a known share. Record hardware, batch size, concurrency, API p95 time, end-to-end events per second, failures and time to empty the queue. Raise rate limits only in the test setup. Reconcile the database: every unique valid event appears once and totals match. Claim only the measured results.

### First prompt for your agent

> Export this document as Markdown, save it as `SPEC.md` in an empty repository, check that both
diagrams' details survived, and send:
>
> Read SPEC.md completely. Treat it as the project requirements. List any contradictions, missing
decisions or local setup blockers. Then give a file-by-file plan and acceptance checks for Phase 0
> only. Wait for my approval before writing code. After approval, build Phase 0, run its checks, show
> actual results, explain the code to me and stop.
>
> Use section 2 text and section 6 text if a diagram is missing.

### Definition of done

A fresh clone starts from documented steps, with filled demo screens. Required tests for completed phases pass in CI. Each completed upgrade has saved evidence. README covers setup, architecture, database diagram, API docs, screenshots, limits and trade-offs. No secrets or real personal data are in the repository. You can explain tenant context, RLS, locking, repeated delivery, attribution and rollback without the agent. You can make a small change and debug a failed test yourself.
