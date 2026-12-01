using AdPilot.Application.Abstractions;
using AdPilot.Application.Common;
using AdPilot.Domain;
using AdPilot.Infrastructure.Persistence;
using AdPilot.Infrastructure.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace AdPilot.Infrastructure.Setup;

/// <summary>
/// Deterministic synthetic demo data: 2 agencies, 3 advertisers each, 5 campaigns
/// per advertiser and 90 days of events ending on the seed date. Attribution is
/// calculated during seeding, budgets and the ledger agree, and every tenant's
/// SESSION_CONTEXT is set while its RLS rows are written.
/// </summary>
public sealed class DemoSeeder(string migratorConnection, IClock clock)
{
    public const string DemoPassword = "Demo_Passw0rd!2026";
    private const int RandomSeed = 20261128;
    private const int UserPoolSize = 240;

    public sealed record Result(bool Seeded, string Summary);

    private sealed record TenantSpec(Guid Id, string Name, string Slug, string[] Advertisers);

    private sealed record CampaignSpec(
        Campaign Campaign, string AdvertiserSlug, bool HasDelivery, int Cpc);

    public async Task<Result> SeedAsync(CancellationToken ct)
    {
        var options = new DbContextOptionsBuilder<AdPilotDbContext>()
            .UseSqlServer(migratorConnection)
            .Options;

        var probeScope = new TenantScope();
        await using (var probe = new AdPilotDbContext(
                         options, probeScope, new TenantSessionContextInterceptor(probeScope)))
        {
            if (await probe.Tenants.AnyAsync(ct))
            {
                return new Result(false, "Seed skipped: the database already has tenants.");
            }
        }

        var today = DateOnly.FromDateTime(clock.UtcNow);
        var now = clock.UtcNow;
        var passwords = new PasswordService();

        var tenants = new[]
        {
            new TenantSpec(Guid.NewGuid(), "Nova Digital", "nova",
                ["Aster Mobile", "Bloom Retail", "Cobalt Finance"]),
            new TenantSpec(Guid.NewGuid(), "Meridian Media", "meridian",
                ["Drift Travel", "Everest Fitness", "Fern Home"]),
        };

        var totals = new SeedTotals();
        foreach (var spec in tenants)
        {
            var tenantTotals = await SeedTenantAsync(options, spec, today, now, passwords, ct);
            totals.Add(tenantTotals);
        }

        return new Result(true,
            $"Seeded 2 agencies, {totals.Advertisers} advertisers, {totals.Campaigns} campaigns, "
            + $"{totals.Events:N0} events, {totals.SpendEntries:N0} spend entries and "
            + $"{totals.Credits:N0} attribution credits ending {today:yyyy-MM-dd} (UTC).");
    }

    private sealed class SeedTotals
    {
        public int Advertisers { get; set; }
        public int Campaigns { get; set; }
        public long Events { get; set; }
        public long SpendEntries { get; set; }
        public long Credits { get; set; }

        public void Add(SeedTotals other)
        {
            Advertisers += other.Advertisers;
            Campaigns += other.Campaigns;
            Events += other.Events;
            SpendEntries += other.SpendEntries;
            Credits += other.Credits;
        }
    }

    private async Task<SeedTotals> SeedTenantAsync(
        DbContextOptions<AdPilotDbContext> options, TenantSpec spec, DateOnly today, DateTime now,
        IPasswordService passwords, CancellationToken ct)
    {
        var scope = new TenantScope();
        scope.Set(spec.Id);
        await using var db = new AdPilotDbContext(
            options, scope, new TenantSessionContextInterceptor(scope));

        db.Tenants.Add(new Tenant { Id = spec.Id, Name = spec.Name });

        var emailDomain = spec.Slug == "nova" ? "alpha" : "beta";
        var admin = NewUser(spec, $"admin@{emailDomain}.", Roles.AgencyAdmin,
            $"{spec.Name} Admin", null, passwords, now);
        var manager = NewUser(spec, $"manager@{emailDomain}.", Roles.CampaignManager,
            $"{spec.Name} Manager", null, passwords, now);
        db.Users.AddRange(admin, manager);

        var advertisers = spec.Advertisers.Select((name, index) =>
        {
            var advertiser = new Advertiser
            {
                Id = Guid.NewGuid(),
                TenantId = spec.Id,
                Name = name,
                IsActive = true,
                CreatedAt = now.AddDays(-100 - index),
            };
            db.Advertisers.Add(advertiser);
            return advertiser;
        }).ToList();

        var viewer = NewUser(spec, $"viewer@{emailDomain}.", Roles.AdvertiserViewer,
            $"{spec.Name} Viewer", advertisers[0].Id, passwords, now);
        db.Users.Add(viewer);

        var totals = new SeedTotals { Advertisers = advertisers.Count };
        var allEvents = new List<AdEvent>();
        var allStats = new List<DailyCampaignStat>();
        var allSpend = new List<SpendEntry>();
        var allCredits = new List<AttributionCredit>();
        var runStarted = now.AddMinutes(-2);

        for (var advertiserIndex = 0; advertiserIndex < advertisers.Count; advertiserIndex++)
        {
            var advertiser = advertisers[advertiserIndex];
            var rng = new Random(RandomSeed + (spec.Slug == "nova" ? 0 : 500) + (advertiserIndex * 31));
            var campaigns = BuildCampaigns(db, spec, advertiser, today, now, rng);
            totals.Campaigns += campaigns.Count;

            var clicks = new List<AdEvent>();
            var conversions = new List<AdEvent>();
            var advertiserStats = new Dictionary<(Guid CampaignId, DateOnly Date), (int Impressions, int Clicks)>();
            var advertiserSpend = new List<SpendEntry>();

            foreach (var campaignSpec in campaigns.Where(c => c.HasDelivery))
            {
                Deliver(
                    spec, campaignSpec, today, rng, clicks, advertiserStats, advertiserSpend);
            }

            GenerateConversions(spec, advertiser, campaigns, today, rng, clicks, conversions);

            var run = new AttributionRun
            {
                Id = Guid.NewGuid(),
                TenantId = spec.Id,
                AdvertiserId = advertiser.Id,
                From = today.AddDays(-90),
                To = today,
                Status = AttributionRunStatus.Succeeded,
                StartedAt = runStarted,
                CompletedAt = runStarted.AddMinutes(1),
            };
            db.AttributionRuns.Add(run);

            var credits = BuildCredits(spec, advertiser, run, clicks, conversions);
            run.ConversionCount = credits.Select(c => c.ConversionId).Distinct().Count();

            allEvents.AddRange(clicks);
            allEvents.AddRange(conversions);
            allEvents.AddRange(BuildImpressions(spec, campaigns, today, new Random(RandomSeed + advertiserIndex)));
            allStats.AddRange(advertiserStats.Select(pair => new DailyCampaignStat
            {
                TenantId = spec.Id,
                CampaignId = pair.Key.CampaignId,
                Date = pair.Key.Date,
                Impressions = pair.Value.Impressions,
                Clicks = pair.Value.Clicks,
            }));
            allSpend.AddRange(advertiserSpend);
            allCredits.AddRange(credits);

            db.AuditLogs.Add(new AuditLog
            {
                TenantId = spec.Id,
                ActorId = admin.Id,
                Action = "attribution.calculated",
                Entity = "Advertiser",
                EntityId = advertiser.Id.ToString(),
                Changes = Json.Serialize(new { after = new { run = run.Id, run.From, run.To } }),
                At = run.CompletedAt!.Value,
            });

            totals.Credits += credits.Count;
        }

        // Campaign-level audit history, so the audit screen has readable rows.
        // Materialise first: adding audit rows runs DetectChanges, which mutates
        // the tracker collection being enumerated.
        var seededCampaigns = db.ChangeTracker.Entries<Campaign>()
            .Select(e => e.Entity)
            .ToList();
        foreach (var campaign in seededCampaigns)
        {
            db.AuditLogs.Add(new AuditLog
            {
                TenantId = spec.Id,
                ActorId = admin.Id,
                Action = "campaign.created",
                Entity = "Campaign",
                EntityId = campaign.Id.ToString(),
                Changes = Json.Serialize(new
                {
                    after = new
                    {
                        campaign.Name,
                        Channel = campaign.Channel.ToString(),
                        Status = campaign.Status.ToString(),
                        campaign.Budget,
                    },
                }),
                At = campaign.CreatedAt,
            });
        }

        db.AuditLogs.Add(new AuditLog
        {
            TenantId = spec.Id,
            ActorId = admin.Id,
            Action = "user.created",
            Entity = "User",
            EntityId = manager.Id.ToString(),
            Changes = Json.Serialize(new { after = new { manager.Email, manager.Role } }),
            At = now.AddDays(-99),
        });

        if (spec.Slug == "nova")
        {
            db.FailedEvents.Add(new FailedEvent
            {
                Id = Guid.NewGuid(),
                TenantId = spec.Id,
                EventId = Guid.NewGuid(),
                CorrelationId = "seed-failed-example-001",
                Reason = "Conversion event must not include campaignId.",
                Attempts = 5,
                Status = FailedEventStatus.Pending,
                CreatedAt = now.AddHours(-6),
                UpdatedAt = now.AddHours(-6),
                Payload = Json.Serialize(new
                {
                    eventId = Guid.NewGuid(),
                    type = "Conversion",
                    advertiserId = advertisers[1].Id,
                    campaignId = advertisers[0].Id,
                    userRef = "demo-seed-cold-user",
                    revenue = 1250.00m,
                    occurredAt = now.AddHours(-7),
                }),
            });
        }

        await db.SaveChangesAsync(ct);

        await BulkCopyAsync("AdEvents", EventsTable(allEvents), spec.Id, ct);
        await BulkCopyAsync("DailyCampaignStats", StatsTable(allStats), spec.Id, ct);
        await BulkCopyAsync("SpendEntries", SpendTable(allSpend), spec.Id, ct);
        await BulkCopyAsync("AttributionCredits", CreditsTable(allCredits), spec.Id, ct);

        totals.Events = allEvents.Count;
        totals.SpendEntries = allSpend.Count;
        return totals;
    }

    private static User NewUser(
        TenantSpec spec, string prefix, string role, string name, Guid? advertiserId,
        IPasswordService passwords, DateTime now) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = spec.Id,
        AdvertiserId = advertiserId,
        Email = $"{prefix}test",
        NormalizedEmail = $"{prefix}test",
        PasswordHash = passwords.Hash(DemoPassword),
        Role = role,
        IsActive = true,
        CreatedAt = now.AddDays(-100),
    };

    private static readonly string[] CampaignNames =
    [
        "Always-On Search",
        "Festive Social Push",
        "Display Retargeting",
        "Video Awareness",
        "Monsoon Sale",
    ];

    private static List<CampaignSpec> BuildCampaigns(
        AdPilotDbContext db, TenantSpec spec, Advertiser advertiser, DateOnly today, DateTime now, Random rng)
    {
        var channels = new[] { Channel.Search, Channel.Social, Channel.Display, Channel.Video, Channel.Search };
        var statuses = new[]
        {
            CampaignStatus.Active, CampaignStatus.Active, CampaignStatus.Paused,
            CampaignStatus.Draft, CampaignStatus.Completed,
        };

        var result = new List<CampaignSpec>();
        for (var i = 0; i < CampaignNames.Length; i++)
        {
            var status = statuses[i];
            var start = today.AddDays(-89 + (i * 4));
            var end = status == CampaignStatus.Completed ? today.AddDays(-12)
                : status == CampaignStatus.Active ? today.AddDays(21)
                : today.AddDays(7);
            var budget = 360_000m + (i * 135_000m) + (rng.Next(20) * 1_000m);

            var campaign = new Campaign
            {
                Id = Guid.NewGuid(),
                TenantId = spec.Id,
                AdvertiserId = advertiser.Id,
                Name = $"{advertiser.Name} – {CampaignNames[i]}",
                Channel = channels[i],
                Status = status,
                StartDate = start,
                EndDate = end,
                Budget = budget,
                Spent = 0,
                CreatedAt = now.AddDays(-90 + i),
            };
            db.Campaigns.Add(campaign);
            result.Add(new CampaignSpec(
                campaign, advertiser.Name, status != CampaignStatus.Draft, 9 + rng.Next(26)));
        }

        return result;
    }

    private static void Deliver(
        TenantSpec spec, CampaignSpec campaignSpec, DateOnly today, Random rng,
        List<AdEvent> clicks, Dictionary<(Guid, DateOnly), (int, int)> stats, List<SpendEntry> spend)
    {
        var campaign = campaignSpec.Campaign;
        var first = campaign.StartDate > today.AddDays(-90) ? campaign.StartDate : today.AddDays(-90);
        var last = campaign.EndDate < today ? campaign.EndDate : today;

        for (var day = first; day <= last; day = day.AddDays(1))
        {
            if (campaign.Spent >= campaign.Budget)
            {
                break;
            }

            var weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var impressions = 30 + rng.Next(60) + (weekend ? 15 : 0);
            var clicksToday = Math.Max(1, (int)Math.Round(impressions * (0.015 + (rng.NextDouble() * 0.03))));

            for (var i = 0; i < clicksToday; i++)
            {
                var occurred = day.ToDateTime(new TimeOnly(8 + rng.Next(11), rng.Next(60)));
                clicks.Add(NewEvent(spec, campaign, AdEventType.Click, occurred, 0m, rng));
            }

            var key = (campaign.Id, day);
            var existing = stats.TryGetValue(key, out var current) ? current : (0, 0);
            stats[key] = (existing.Item1 + impressions, existing.Item2 + clicksToday);

            var remaining = campaign.Budget - campaign.Spent;
            var daily = Math.Round(Math.Min(remaining, clicksToday * campaignSpec.Cpc), 2);
            if (daily <= 0)
            {
                continue;
            }

            campaign.Spent += daily;
            spend.Add(new SpendEntry
            {
                Id = Guid.NewGuid(),
                TenantId = spec.Id,
                CampaignId = campaign.Id,
                Amount = daily,
                OccurredAt = day.ToDateTime(new TimeOnly(20, 0)),
                IdempotencyKey = $"seed-{campaign.Id:N}-{day:yyyyMMdd}",
                RequestHash = Convert.ToHexString(
                    System.Security.Cryptography.SHA256.HashData(
                        System.Text.Encoding.UTF8.GetBytes($"seed|{campaign.Id:N}|{daily:0.00}"))),
                ActorId = null,
            });
        }
    }

    private static List<AdEvent> BuildImpressions(
        TenantSpec spec, List<CampaignSpec> campaigns, DateOnly today, Random rng)
    {
        var impressions = new List<AdEvent>();
        foreach (var campaignSpec in campaigns.Where(c => c.HasDelivery))
        {
            var campaign = campaignSpec.Campaign;
            var first = campaign.StartDate > today.AddDays(-90) ? campaign.StartDate : today.AddDays(-90);
            var last = campaign.EndDate < today ? campaign.EndDate : today;
            for (var day = first; day <= last; day = day.AddDays(1))
            {
                var count = 20 + rng.Next(25);
                for (var i = 0; i < count; i++)
                {
                    var occurred = day.ToDateTime(new TimeOnly(8 + rng.Next(11), rng.Next(60)));
                    impressions.Add(NewEvent(spec, campaign, AdEventType.Impression, occurred, 0m, rng));
                }
            }
        }

        return impressions;
    }

    private static AdEvent NewEvent(
        TenantSpec spec, Campaign campaign, AdEventType type, DateTime occurred, decimal revenue, Random rng)
    {
        var userRef = $"demo-{spec.Slug}-{rng.Next(UserPoolSize):D3}";
        return new AdEvent
        {
            Id = Guid.NewGuid(),
            TenantId = spec.Id,
            EventId = Guid.NewGuid(),
            Type = type,
            AdvertiserId = campaign.AdvertiserId,
            CampaignId = campaign.Id,
            UserRef = userRef,
            Revenue = revenue,
            OccurredAt = occurred,
            ReceivedAt = occurred.AddSeconds(1),
            PayloadHash = Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes($"{type}|{userRef}|{occurred:O}|{revenue:0.00}"))),
        };
    }

    private static void GenerateConversions(
        TenantSpec spec, Advertiser advertiser, List<CampaignSpec> campaigns, DateOnly today,
        Random rng, List<AdEvent> clicks, List<AdEvent> conversions)
    {
        for (var day = today.AddDays(-90); day <= today; day = day.AddDays(1))
        {
            var dayClicks = clicks.Where(c => DateOnly.FromDateTime(c.OccurredAt) == day).ToList();
            if (dayClicks.Count == 0)
            {
                continue;
            }

            var conversionCount = Math.Max(1, (int)Math.Round(dayClicks.Count * (0.03 + (rng.NextDouble() * 0.05))));
            for (var i = 0; i < conversionCount; i++)
            {
                var cold = rng.NextDouble() < 0.18;
                var userRef = cold
                    ? $"cold-{spec.Slug}-{day:MMdd}-{i:D2}"
                    : dayClicks[rng.Next(dayClicks.Count)].UserRef;
                var revenue = Math.Round((decimal)(400 + (rng.NextDouble() * 4600)), 2);
                var occurred = day.ToDateTime(new TimeOnly(12 + rng.Next(10), rng.Next(60)));

                conversions.Add(new AdEvent
                {
                    Id = Guid.NewGuid(),
                    TenantId = spec.Id,
                    EventId = Guid.NewGuid(),
                    Type = AdEventType.Conversion,
                    AdvertiserId = advertiser.Id,
                    CampaignId = null,
                    UserRef = userRef,
                    Revenue = revenue,
                    OccurredAt = occurred,
                    ReceivedAt = occurred.AddSeconds(1),
                    PayloadHash = Convert.ToHexString(
                        System.Security.Cryptography.SHA256.HashData(
                            System.Text.Encoding.UTF8.GetBytes($"Conversion|{userRef}|{occurred:O}|{revenue:0.00}"))),
                });
            }
        }
    }

    private static List<AttributionCredit> BuildCredits(
        TenantSpec spec, Advertiser advertiser, AttributionRun run,
        List<AdEvent> clicks, List<AdEvent> conversions)
    {
        var credits = new List<AttributionCredit>();
        foreach (var conversion in conversions)
        {
            var eligible = AttributionMath
                .EligibleTouches(clicks, advertiser.Id, conversion.UserRef, conversion.OccurredAt)
                .ToList();
            if (eligible.Count == 0)
            {
                continue;
            }

            var cents = (long)Math.Round(conversion.Revenue * 100m);
            foreach (var model in Enum.GetValues<AttributionModel>())
            {
                foreach (var split in AttributionMath.Allocate(model, cents, eligible.Count))
                {
                    var touch = eligible[split.TouchIndex];
                    credits.Add(new AttributionCredit
                    {
                        Id = Guid.NewGuid(),
                        TenantId = spec.Id,
                        ConversionId = conversion.EventId,
                        TouchId = touch.EventId,
                        CampaignId = touch.CampaignId!.Value,
                        Model = model,
                        Fraction = split.Fraction,
                        Revenue = split.Revenue,
                        RunId = run.Id,
                    });
                }
            }
        }

        return credits;
    }

    // ---------- chunked insert (RDS Free Tier can't handle SqlBulkCopy) ----------

    private async Task BulkCopyAsync(string table, DataTable data, Guid tenantId, CancellationToken ct)
    {
        if (data.Rows.Count == 0)
        {
            return;
        }

        // 500 rows per statement: few round trips over the link to RDS while
        // staying well inside SQL Server's 1000-row VALUES limit.
        const int chunkSize = 500;
        var columns = data.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
        var colList = string.Join(", ", columns.Select(c => $"[{c}]"));

        // One connection for every chunk: opening a fresh connection per 100 rows
        // meant ~1000 round trips to a remote (RDS) database and multi-minute seeds.
        await using var connection = new SqlConnection(migratorConnection);
        await connection.OpenAsync(ct);

        for (var offset = 0; offset < data.Rows.Count; offset += chunkSize)
        {
            await using (var ctx = connection.CreateCommand())
            {
                ctx.CommandText = """
                    -- Deliberately not @read_only = 1: SQL Server then refuses to
                    -- change the key for the life of that physical connection, and the
                    -- pooled connection fails the next request (and the EF interceptor)
                    -- with "key 'TenantId' has been set as read_only".
                    EXEC sys.sp_set_session_context @key = N'TenantId', @value = NULL;
                    EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant;
                    """;
                var p = ctx.CreateParameter();
                p.ParameterName = "@tenant";
                p.Value = tenantId;
                ctx.Parameters.Add(p);
                await ctx.ExecuteNonQueryAsync(ct);
            }

            var end = Math.Min(offset + chunkSize, data.Rows.Count);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"INSERT INTO dbo.[{table}] ({colList}) VALUES");

            for (var i = offset; i < end; i++)
            {
                if (i > offset) sb.AppendLine(",");
                sb.Append('(');
                for (var c = 0; c < columns.Count; c++)
                {
                    if (c > 0) sb.Append(", ");
                    var val = data.Rows[i][c];
                    if (val is DBNull || val is null)
                        sb.Append("NULL");
                    else if (val is Guid g)
                        sb.Append($"'{g}'");
                    else if (val is string s)
                        sb.Append($"'{s.Replace("'", "''")}'");
                    else if (val is DateTime dt)
                        sb.Append($"'{dt:yyyy-MM-ddTHH:mm:ss.fff}'");
                    else if (val is decimal d)
                        sb.Append(d.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    else if (val is int n)
                        sb.Append(n);
                    else if (val is long l)
                        sb.Append(l);
                    else
                        sb.Append($"'{val}'");
                }
                sb.Append(')');
            }

            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 120;
            cmd.CommandText = sb.ToString();
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static DataTable EventsTable(List<AdEvent> events)
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(Guid));
        table.Columns.Add("TenantId", typeof(Guid));
        table.Columns.Add("EventId", typeof(Guid));
        table.Columns.Add("Type", typeof(string));
        table.Columns.Add("AdvertiserId", typeof(Guid));
        table.Columns.Add("CampaignId", typeof(Guid));
        table.Columns.Add("UserRef", typeof(string));
        table.Columns.Add("Revenue", typeof(decimal));
        table.Columns.Add("OccurredAt", typeof(DateTime));
        table.Columns.Add("ReceivedAt", typeof(DateTime));
        table.Columns.Add("PayloadHash", typeof(string));

        foreach (var e in events)
        {
            table.Rows.Add(
                e.Id, e.TenantId, e.EventId, e.Type.ToString(), e.AdvertiserId,
                e.CampaignId ?? (object)DBNull.Value, e.UserRef, e.Revenue,
                e.OccurredAt, e.ReceivedAt, e.PayloadHash);
        }

        return table;
    }

    private static DataTable StatsTable(List<DailyCampaignStat> stats)
    {
        var table = new DataTable();
        table.Columns.Add("TenantId", typeof(Guid));
        table.Columns.Add("CampaignId", typeof(Guid));
        table.Columns.Add("Date", typeof(DateTime));
        table.Columns.Add("Impressions", typeof(int));
        table.Columns.Add("Clicks", typeof(int));
        foreach (var s in stats)
        {
            table.Rows.Add(s.TenantId, s.CampaignId, s.Date.ToDateTime(TimeOnly.MinValue), s.Impressions, s.Clicks);
        }

        return table;
    }

    private static DataTable SpendTable(List<SpendEntry> spend)
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(Guid));
        table.Columns.Add("TenantId", typeof(Guid));
        table.Columns.Add("CampaignId", typeof(Guid));
        table.Columns.Add("Amount", typeof(decimal));
        table.Columns.Add("OccurredAt", typeof(DateTime));
        table.Columns.Add("IdempotencyKey", typeof(string));
        table.Columns.Add("RequestHash", typeof(string));
        table.Columns.Add("ActorId", typeof(Guid));
        foreach (var s in spend)
        {
            table.Rows.Add(
                s.Id, s.TenantId, s.CampaignId, s.Amount, s.OccurredAt,
                s.IdempotencyKey, s.RequestHash, s.ActorId ?? (object)DBNull.Value);
        }

        return table;
    }

    private static DataTable CreditsTable(List<AttributionCredit> credits)
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(Guid));
        table.Columns.Add("TenantId", typeof(Guid));
        table.Columns.Add("ConversionId", typeof(Guid));
        table.Columns.Add("TouchId", typeof(Guid));
        table.Columns.Add("CampaignId", typeof(Guid));
        table.Columns.Add("Model", typeof(string));
        table.Columns.Add("Fraction", typeof(decimal));
        table.Columns.Add("Revenue", typeof(decimal));
        table.Columns.Add("RunId", typeof(Guid));
        foreach (var c in credits)
        {
            table.Rows.Add(
                c.Id, c.TenantId, c.ConversionId, c.TouchId, c.CampaignId,
                c.Model.ToString(), c.Fraction, c.Revenue, c.RunId);
        }

        return table;
    }
}
