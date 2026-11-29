# AdPilot — 5-Minute Demo Script

## Setup (before the demo)

```bash
docker compose up --build -d
# Wait for all services to be healthy (~60s on first run)
docker compose ps   # all services should show "healthy" or "Up"
```

Open http://127.0.0.1:8080 in a browser.

## 1. Login and Multi-Tenancy (30s)

- Click **Agency admin — Alpha** demo button → logs in as `admin@alpha.test` (Nova Digital)
- Point out the sidebar: Dashboard, Campaigns, Attribution, Advertisers, Failed Events, Audit Log, Settings
- Note: "All data is synthetic — no real ad spend or personal data"

## 2. Dashboard Overview (60s)

- Show the **Dashboard** with filled metric cards: Spend, Revenue, ROAS, Conversions
- Point out period comparison (change percentages vs previous period)
- Show the **Spend and Revenue trend** chart and **ROAS by channel** chart
- Use filters: select an advertiser, change the date range
- Hover over a metric card to see the formula tooltip (e.g., ROAS = revenue / spend)

## 3. Campaign Management (60s)

- Navigate to **Campaigns** → show the list with search, filters, sorting
- Click **New Campaign** → fill in name, advertiser, channel, dates, budget → **Create Draft**
- Show the campaign detail: summary, lifecycle actions
- Activate the campaign: **Draft → Active**
- Show budget progress bar and the spend ledger

## 4. Attribution (45s)

- Navigate to **Attribution**
- Select an advertiser and date range → click **Recalculate**
- Show the three models: First-touch, Last-touch, Linear
- Compare how credit allocation differs between models
- Point out unattributed conversions count and revenue

## 5. Ask AdPilot Assistant (45s)

- Click the **Ask AdPilot** button in the header
- Ask: "How did we do in the last 30 days?" → show the data card response
- Ask: "Which channel has the best ROAS?" → show channel comparison
- Ask: "What is CPA?" → show the metric definition
- Note: "This is Guided mode — no external AI model, all data from the same APIs"

## 6. Tenant Isolation (30s)

- Log out → log in as **Agency admin — Beta** (`admin@beta.test`, Meridian Media)
- Show that campaigns, advertisers and dashboard show completely different data
- "Row-Level Security in SQL Server ensures tenant A cannot access tenant B's data, even if the app has a bug"

## 7. Technical Highlights (30s)

- Show `/health/live` and `/health/ready` (mention: readiness checks SQL Server)
- Show Swagger UI at `/swagger` (Development mode only)
- Mention: "96+ backend tests, 18 frontend tests, 13 Python tests, BDD scenarios with Reqnroll"

## Key Talking Points

- **Multi-tenancy**: RLS policies with SESSION_CONTEXT, composite foreign keys, least-privilege DB login
- **Budget safety**: UPDLOCK locking, idempotent spend entries, proven with 200 concurrent requests
- **Event pipeline**: RabbitMQ quorum queues, publisher confirms, deduplication, retry/DLQ
- **Attribution**: Python FastAPI service, 3 models, decimal rounding with remainder allocation
- **Observability**: Correlation IDs end-to-end, structured JSON logs, ELK stack (optional profile)
- **Deployment**: CI workflows, health-check-based rollback, SHA-tagged images
