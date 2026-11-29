#!/usr/bin/env python3
"""Generate deterministic benchmark data for the SQL performance lab (W13).

Outputs a SQL script that:
  1. Creates the AdPilotBenchmark database (idempotent).
  2. Mirrors the production schema (tables, indexes, RLS).
  3. Bulk-inserts tenants, advertisers, campaigns, events, spend entries,
     daily stats, and attribution data.

Usage:
    python3 tools/benchmark/generate-data.py > tools/benchmark/seed-benchmark.sql
    # Then execute with sqlcmd against the SA login.
"""

import argparse
import hashlib
import random
import uuid
from datetime import datetime, timedelta
from decimal import Decimal

SEED = 42
CHANNELS = ["Search", "Social", "Display", "Video"]
EVENT_TYPES = ["Impression", "Click", "Conversion"]
STATUSES = ["Draft", "Active", "Paused", "Completed"]

def deterministic_uuid(namespace: int, index: int) -> str:
    raw = hashlib.md5(f"{namespace}:{index}".encode()).hexdigest()
    return f"{raw[:8]}-{raw[8:12]}-{raw[12:16]}-{raw[16:20]}-{raw[20:32]}"

def sql_str(s: str) -> str:
    return "N'" + s.replace("'", "''") + "'"

def sql_uuid(u: str) -> str:
    return f"'{u}'"

def main():
    parser = argparse.ArgumentParser(description="Generate benchmark data SQL")
    parser.add_argument("--events", type=int, default=1_000_000, help="Target event count")
    parser.add_argument("--tenants", type=int, default=4, help="Number of tenants")
    parser.add_argument("--advertisers-per-tenant", type=int, default=5, help="Advertisers per tenant")
    parser.add_argument("--campaigns-per-advertiser", type=int, default=8, help="Campaigns per advertiser")
    parser.add_argument("--days", type=int, default=90, help="Days of data")
    args = parser.parse_args()

    rng = random.Random(SEED)
    end_date = datetime(2026, 11, 28)
    start_date = end_date - timedelta(days=args.days)

    num_campaigns = args.tenants * args.advertisers_per_tenant * args.campaigns_per_advertiser
    events_per_campaign = args.events // num_campaigns

    print("-- AdPilot Benchmark Data Generator")
    print(f"-- Seed: {SEED}, Events: {args.events}, Tenants: {args.tenants}")
    print(f"-- Advertisers/tenant: {args.advertisers_per_tenant}, Campaigns/advertiser: {args.campaigns_per_advertiser}")
    print(f"-- Days: {args.days}, Date range: {start_date.date()} to {end_date.date()}")
    print()

    # Database creation
    print("""\
-- Create benchmark database (idempotent)
IF DB_ID('AdPilotBenchmark') IS NULL
    CREATE DATABASE AdPilotBenchmark;
GO
USE AdPilotBenchmark;
GO

-- Drop existing objects for clean regeneration
IF OBJECT_ID('dbo.TenantPolicy_AdEvents') IS NOT NULL DROP SECURITY POLICY dbo.TenantPolicy_AdEvents;
IF OBJECT_ID('dbo.TenantPolicy_Campaigns') IS NOT NULL DROP SECURITY POLICY dbo.TenantPolicy_Campaigns;
IF OBJECT_ID('dbo.TenantPolicy_Advertisers') IS NOT NULL DROP SECURITY POLICY dbo.TenantPolicy_Advertisers;
IF OBJECT_ID('dbo.TenantPolicy_SpendEntries') IS NOT NULL DROP SECURITY POLICY dbo.TenantPolicy_SpendEntries;
IF OBJECT_ID('dbo.TenantPolicy_DailyCampaignStats') IS NOT NULL DROP SECURITY POLICY dbo.TenantPolicy_DailyCampaignStats;
IF OBJECT_ID('dbo.TenantPolicy_AttributionCredits') IS NOT NULL DROP SECURITY POLICY dbo.TenantPolicy_AttributionCredits;
IF OBJECT_ID('dbo.fn_TenantAccess_AdEvents') IS NOT NULL DROP FUNCTION dbo.fn_TenantAccess_AdEvents;
IF OBJECT_ID('dbo.fn_TenantAccess_Campaigns') IS NOT NULL DROP FUNCTION dbo.fn_TenantAccess_Campaigns;
IF OBJECT_ID('dbo.fn_TenantAccess_Advertisers') IS NOT NULL DROP FUNCTION dbo.fn_TenantAccess_Advertisers;
IF OBJECT_ID('dbo.fn_TenantAccess_SpendEntries') IS NOT NULL DROP FUNCTION dbo.fn_TenantAccess_SpendEntries;
IF OBJECT_ID('dbo.fn_TenantAccess_DailyCampaignStats') IS NOT NULL DROP FUNCTION dbo.fn_TenantAccess_DailyCampaignStats;
IF OBJECT_ID('dbo.fn_TenantAccess_AttributionCredits') IS NOT NULL DROP FUNCTION dbo.fn_TenantAccess_AttributionCredits;
DROP TABLE IF EXISTS dbo.AttributionCredits;
DROP TABLE IF EXISTS dbo.DailyCampaignStats;
DROP TABLE IF EXISTS dbo.SpendEntries;
DROP TABLE IF EXISTS dbo.AdEvents;
DROP TABLE IF EXISTS dbo.Campaigns;
DROP TABLE IF EXISTS dbo.Advertisers;
DROP TABLE IF EXISTS dbo.Tenants;
GO
""")

    # Schema (mirrors production)
    print("""\
CREATE TABLE dbo.Tenants (
    Id uniqueidentifier NOT NULL PRIMARY KEY,
    Name nvarchar(120) NOT NULL
);

CREATE TABLE dbo.Advertisers (
    Id uniqueidentifier NOT NULL PRIMARY KEY,
    TenantId uniqueidentifier NOT NULL REFERENCES dbo.Tenants(Id),
    Name nvarchar(120) NOT NULL,
    IsActive bit NOT NULL DEFAULT 1,
    CreatedAt datetime2 NOT NULL,
    CONSTRAINT AK_Advertisers_TenantId_Id UNIQUE (TenantId, Id)
);

CREATE TABLE dbo.Campaigns (
    Id uniqueidentifier NOT NULL PRIMARY KEY,
    TenantId uniqueidentifier NOT NULL,
    AdvertiserId uniqueidentifier NOT NULL,
    Name nvarchar(120) NOT NULL,
    Channel nvarchar(16) NOT NULL,
    Status nvarchar(16) NOT NULL,
    StartDate datetime2 NOT NULL,
    EndDate datetime2 NOT NULL,
    Budget decimal(18,2) NOT NULL,
    Spent decimal(18,2) NOT NULL DEFAULT 0,
    RowVersion rowversion NOT NULL,
    CreatedAt datetime2 NOT NULL,
    CONSTRAINT AK_Campaigns_TenantId_Id UNIQUE (TenantId, Id),
    CONSTRAINT CK_Campaigns_Budget CHECK (Budget > 0 AND Spent >= 0 AND Spent <= Budget),
    CONSTRAINT FK_Campaigns_Advertisers FOREIGN KEY (TenantId, AdvertiserId)
        REFERENCES dbo.Advertisers (TenantId, Id)
);

CREATE TABLE dbo.AdEvents (
    Id uniqueidentifier NOT NULL PRIMARY KEY,
    TenantId uniqueidentifier NOT NULL,
    EventId uniqueidentifier NOT NULL,
    Type nvarchar(16) NOT NULL,
    AdvertiserId uniqueidentifier NOT NULL,
    CampaignId uniqueidentifier NULL,
    UserRef nvarchar(64) NOT NULL,
    Revenue decimal(18,2) NOT NULL DEFAULT 0,
    OccurredAt datetime2 NOT NULL,
    ReceivedAt datetime2 NOT NULL,
    PayloadHash nvarchar(64) NOT NULL,
    CONSTRAINT CK_AdEvents_Revenue CHECK (Revenue >= 0),
    CONSTRAINT FK_AdEvents_Advertisers FOREIGN KEY (TenantId, AdvertiserId)
        REFERENCES dbo.Advertisers (TenantId, Id),
    CONSTRAINT FK_AdEvents_Campaigns FOREIGN KEY (TenantId, CampaignId)
        REFERENCES dbo.Campaigns (TenantId, Id)
);

CREATE TABLE dbo.SpendEntries (
    Id uniqueidentifier NOT NULL PRIMARY KEY,
    TenantId uniqueidentifier NOT NULL,
    CampaignId uniqueidentifier NOT NULL,
    Amount decimal(18,2) NOT NULL,
    OccurredAt datetime2 NOT NULL,
    IdempotencyKey nvarchar(128) NOT NULL,
    RequestHash nvarchar(64) NOT NULL,
    ActorId uniqueidentifier NULL,
    CONSTRAINT CK_SpendEntries_Amount CHECK (Amount > 0),
    CONSTRAINT FK_SpendEntries_Campaigns FOREIGN KEY (TenantId, CampaignId)
        REFERENCES dbo.Campaigns (TenantId, Id)
);

CREATE TABLE dbo.DailyCampaignStats (
    TenantId uniqueidentifier NOT NULL,
    CampaignId uniqueidentifier NOT NULL,
    Date datetime2 NOT NULL,
    Impressions int NOT NULL DEFAULT 0,
    Clicks int NOT NULL DEFAULT 0,
    CONSTRAINT PK_DailyCampaignStats PRIMARY KEY (TenantId, CampaignId, Date),
    CONSTRAINT FK_DailyCampaignStats_Campaigns FOREIGN KEY (TenantId, CampaignId)
        REFERENCES dbo.Campaigns (TenantId, Id)
);

CREATE TABLE dbo.AttributionCredits (
    Id uniqueidentifier NOT NULL PRIMARY KEY,
    TenantId uniqueidentifier NOT NULL,
    ConversionId uniqueidentifier NOT NULL,
    TouchId uniqueidentifier NOT NULL,
    CampaignId uniqueidentifier NOT NULL,
    Model nvarchar(16) NOT NULL,
    Fraction decimal(9,6) NOT NULL,
    Revenue decimal(18,2) NOT NULL,
    RunId uniqueidentifier NOT NULL,
    CONSTRAINT FK_AttributionCredits_Campaigns FOREIGN KEY (TenantId, CampaignId)
        REFERENCES dbo.Campaigns (TenantId, Id)
);
GO

-- Production indexes
CREATE UNIQUE INDEX IX_AdEvents_TenantId_EventId ON dbo.AdEvents (TenantId, EventId);
CREATE INDEX IX_AdEvents_Tenant_Advertiser_User_Time ON dbo.AdEvents (TenantId, AdvertiserId, UserRef, OccurredAt) INCLUDE (Type, CampaignId);
CREATE INDEX IX_AdEvents_TenantId_CampaignId ON dbo.AdEvents (TenantId, CampaignId);
CREATE INDEX IX_AdEvents_TenantId_OccurredAt ON dbo.AdEvents (TenantId, OccurredAt);
CREATE INDEX IX_Campaigns_TenantId_AdvertiserId_Status ON dbo.Campaigns (TenantId, AdvertiserId, Status);
CREATE INDEX IX_SpendEntries_TenantId_CampaignId_OccurredAt ON dbo.SpendEntries (TenantId, CampaignId, OccurredAt);
CREATE UNIQUE INDEX IX_SpendEntries_TenantId_IdempotencyKey ON dbo.SpendEntries (TenantId, IdempotencyKey);
CREATE INDEX IX_AttributionCredits_TenantId_Model_CampaignId ON dbo.AttributionCredits (TenantId, Model, CampaignId);
GO
""")

    # RLS (mirrors production)
    for table in ["Advertisers", "Campaigns", "AdEvents", "SpendEntries", "DailyCampaignStats", "AttributionCredits"]:
        print(f"""\
CREATE FUNCTION dbo.fn_TenantAccess_{table}(@TenantId uniqueidentifier)
RETURNS TABLE WITH SCHEMABINDING
AS RETURN SELECT 1 AS allowed WHERE @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
GO
CREATE SECURITY POLICY dbo.TenantPolicy_{table}
    ADD FILTER PREDICATE dbo.fn_TenantAccess_{table}(TenantId) ON dbo.{table},
    ADD BLOCK PREDICATE dbo.fn_TenantAccess_{table}(TenantId) ON dbo.{table} AFTER INSERT,
    ADD BLOCK PREDICATE dbo.fn_TenantAccess_{table}(TenantId) ON dbo.{table} AFTER UPDATE,
    ADD BLOCK PREDICATE dbo.fn_TenantAccess_{table}(TenantId) ON dbo.{table} BEFORE UPDATE,
    ADD BLOCK PREDICATE dbo.fn_TenantAccess_{table}(TenantId) ON dbo.{table} BEFORE DELETE
    WITH (STATE = ON);
GO
""")

    # App login for the benchmark database
    print("""\
-- Create app login in benchmark DB (mirrors production least-privilege)
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = 'adpilot_app')
BEGIN
    CREATE USER adpilot_app FOR LOGIN adpilot_app;
END
GRANT SELECT, INSERT, UPDATE ON dbo.Tenants TO adpilot_app;
GRANT SELECT, INSERT, UPDATE ON dbo.Advertisers TO adpilot_app;
GRANT SELECT, INSERT, UPDATE ON dbo.Campaigns TO adpilot_app;
GRANT SELECT, INSERT, UPDATE ON dbo.AdEvents TO adpilot_app;
GRANT SELECT, INSERT, UPDATE ON dbo.SpendEntries TO adpilot_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.DailyCampaignStats TO adpilot_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.AttributionCredits TO adpilot_app;
GO
""")

    # Generate data
    tenants = []
    advertisers = []
    campaigns = []

    for t in range(args.tenants):
        tid = deterministic_uuid(0, t)
        tname = f"BenchAgency{t+1}"
        tenants.append((tid, tname))

        for a in range(args.advertisers_per_tenant):
            aid = deterministic_uuid(1, t * 100 + a)
            aname = f"Advertiser_{t+1}_{a+1}"
            advertisers.append((aid, tid, aname))

            for c in range(args.campaigns_per_advertiser):
                cid = deterministic_uuid(2, t * 10000 + a * 100 + c)
                cname = f"Campaign_{t+1}_{a+1}_{c+1}"
                channel = CHANNELS[c % len(CHANNELS)]
                status = "Active" if c < args.campaigns_per_advertiser - 1 else rng.choice(STATUSES)
                cstart = start_date + timedelta(days=rng.randint(0, 10))
                cend = end_date + timedelta(days=rng.randint(0, 30))
                budget = Decimal(rng.randint(5000, 500000))
                campaigns.append((cid, tid, aid, cname, channel, status, cstart, cend, budget))

    # Tenants
    print("-- Tenants")
    for tid, tname in tenants:
        print(f"INSERT INTO dbo.Tenants (Id, Name) VALUES ({sql_uuid(tid)}, {sql_str(tname)});")
    print("GO\n")

    # Advertisers
    print("-- Advertisers")
    for aid, tid, aname in advertisers:
        print(f"INSERT INTO dbo.Advertisers (Id, TenantId, Name, IsActive, CreatedAt) "
              f"VALUES ({sql_uuid(aid)}, {sql_uuid(tid)}, {sql_str(aname)}, 1, '2026-08-01');")
    print("GO\n")

    # Campaigns (initially with Spent=0, updated later)
    print("-- Campaigns")
    for cid, tid, aid, cname, channel, status, cstart, cend, budget in campaigns:
        print(f"INSERT INTO dbo.Campaigns (Id, TenantId, AdvertiserId, Name, Channel, Status, StartDate, EndDate, Budget, Spent, CreatedAt) "
              f"VALUES ({sql_uuid(cid)}, {sql_uuid(tid)}, {sql_uuid(aid)}, {sql_str(cname)}, "
              f"{sql_str(channel)}, {sql_str(status)}, '{cstart:%Y-%m-%dT00:00:00}', '{cend:%Y-%m-%dT00:00:00}', "
              f"{budget}, 0, '2026-08-01');")
    print("GO\n")

    # Events in batches
    print("-- Events")
    print("SET NOCOUNT ON;")
    print("GO\n")

    total_events = 0
    batch_size = 500
    batch = []
    # Track per-campaign stats for DailyCampaignStats and spend
    daily_stats: dict[tuple[str, str, str], tuple[int, int]] = {}  # (tid, cid, date) -> (impressions, clicks)
    campaign_spend: dict[str, Decimal] = {c[0]: Decimal(0) for c in campaigns}
    spend_entries: list[tuple] = []

    for ci, (cid, tid, aid, cname, channel, status, cstart, cend, budget) in enumerate(campaigns):
        n_events = events_per_campaign + (1 if ci < args.events % num_campaigns else 0)

        for ei in range(n_events):
            eid = deterministic_uuid(3, ci * events_per_campaign + ei)
            event_id = deterministic_uuid(4, ci * events_per_campaign + ei)
            day_offset = rng.randint(0, args.days - 1)
            occurred = start_date + timedelta(days=day_offset, hours=rng.randint(0, 23), minutes=rng.randint(0, 59))
            received = occurred + timedelta(seconds=rng.randint(1, 300))
            user_ref = f"bench-user-{rng.randint(0, 999):03d}"
            payload_hash = hashlib.sha256(f"{event_id}:{ci}:{ei}".encode()).hexdigest()[:64]

            r = rng.random()
            if r < 0.60:
                etype = "Impression"
                revenue = Decimal(0)
                ecid = cid
            elif r < 0.90:
                etype = "Click"
                revenue = Decimal(0)
                ecid = cid
            else:
                etype = "Conversion"
                revenue = Decimal(rng.randint(100, 50000)) / Decimal(100)
                ecid = "NULL"  # conversions have no campaign

            # Track stats
            date_key = occurred.strftime("%Y-%m-%dT00:00:00")
            stats_key = (tid, cid, date_key)
            imp, clk = daily_stats.get(stats_key, (0, 0))
            if etype == "Impression":
                imp += 1
            elif etype == "Click":
                clk += 1
            daily_stats[stats_key] = (imp, clk)

            campaign_id_sql = f"NULL" if ecid == "NULL" else sql_uuid(ecid)
            batch.append(
                f"INSERT INTO dbo.AdEvents (Id,TenantId,EventId,Type,AdvertiserId,CampaignId,UserRef,Revenue,OccurredAt,ReceivedAt,PayloadHash) "
                f"VALUES ({sql_uuid(eid)},{sql_uuid(tid)},{sql_uuid(event_id)},{sql_str(etype)},{sql_uuid(aid)},"
                f"{campaign_id_sql},{sql_str(user_ref)},{revenue},'{occurred:%Y-%m-%dT%H:%M:%S}','{received:%Y-%m-%dT%H:%M:%S}',{sql_str(payload_hash)});"
            )
            total_events += 1

            if len(batch) >= batch_size:
                print("\n".join(batch))
                print("GO")
                batch = []

        # Spend entries for this campaign (a few per day)
        if status in ("Active", "Paused", "Completed"):
            days_active = min(args.days, (cend - cstart).days)
            spend_per_day = budget / max(days_active, 1) * Decimal("0.6")
            total_campaign_spend = Decimal(0)
            for d in range(min(days_active, args.days)):
                amount = min(spend_per_day + Decimal(rng.randint(-50, 50)), budget - total_campaign_spend)
                if amount <= 0:
                    break
                total_campaign_spend += amount
                if total_campaign_spend > budget:
                    total_campaign_spend = budget
                    amount = budget - (total_campaign_spend - amount)
                    if amount <= 0:
                        break

                spend_date = cstart + timedelta(days=d, hours=12)
                seid = deterministic_uuid(5, ci * 1000 + d)
                ikey = f"bench-{ci}-{d}"
                rhash = hashlib.sha256(ikey.encode()).hexdigest()[:64]
                spend_entries.append((seid, tid, cid, amount, spend_date, ikey, rhash))

            campaign_spend[cid] = total_campaign_spend

    if batch:
        print("\n".join(batch))
        print("GO")

    print(f"\n-- Total events: {total_events}")
    print()

    # Spend entries
    print("-- Spend entries")
    batch = []
    for seid, tid, cid, amount, occ, ikey, rhash in spend_entries:
        batch.append(
            f"INSERT INTO dbo.SpendEntries (Id,TenantId,CampaignId,Amount,OccurredAt,IdempotencyKey,RequestHash,ActorId) "
            f"VALUES ({sql_uuid(seid)},{sql_uuid(tid)},{sql_uuid(cid)},{amount},'{occ:%Y-%m-%dT%H:%M:%S}',{sql_str(ikey)},{sql_str(rhash)},NULL);"
        )
        if len(batch) >= batch_size:
            print("\n".join(batch))
            print("GO")
            batch = []
    if batch:
        print("\n".join(batch))
        print("GO")
    print()

    # Update campaign Spent totals
    print("-- Update campaign Spent totals")
    for cid, spent in campaign_spend.items():
        if spent > 0:
            print(f"UPDATE dbo.Campaigns SET Spent = {spent} WHERE Id = {sql_uuid(cid)};")
    print("GO\n")

    # DailyCampaignStats
    print("-- DailyCampaignStats")
    batch = []
    for (tid, cid, date_str), (imp, clk) in daily_stats.items():
        if imp > 0 or clk > 0:
            batch.append(
                f"INSERT INTO dbo.DailyCampaignStats (TenantId,CampaignId,Date,Impressions,Clicks) "
                f"VALUES ({sql_uuid(tid)},{sql_uuid(cid)},'{date_str}',{imp},{clk});"
            )
            if len(batch) >= batch_size:
                print("\n".join(batch))
                print("GO")
                batch = []
    if batch:
        print("\n".join(batch))
        print("GO")
    print()

    # Summary
    print(f"-- Data generation complete.")
    print(f"-- Tenants: {len(tenants)}")
    print(f"-- Advertisers: {len(advertisers)}")
    print(f"-- Campaigns: {len(campaigns)}")
    print(f"-- Events: {total_events}")
    print(f"-- Spend entries: {len(spend_entries)}")
    print(f"-- Daily stat rows: {len([k for k in daily_stats if daily_stats[k][0] > 0 or daily_stats[k][1] > 0])}")
    print()
    print("PRINT 'Benchmark data loaded successfully.';")
    print("GO")


if __name__ == "__main__":
    main()
