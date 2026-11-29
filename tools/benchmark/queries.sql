-- AdPilot Benchmark Queries (W13 Performance Lab)
-- Each query runs under the app login with RLS active.
-- The session context must be set before executing.

-- ============================================================
-- Query 1: Daily Trend (spend and impressions/clicks by date)
-- ============================================================

-- Stage A: Raw events baseline (no summary table)
-- Aggregates directly from AdEvents + SpendEntries
DECLARE @from1 datetime2 = '2026-09-01', @to1 datetime2 = '2026-11-28';

SELECT
    CAST(e.OccurredAt AS date) AS [Date],
    SUM(CASE WHEN e.Type = 'Impression' THEN 1 ELSE 0 END) AS Impressions,
    SUM(CASE WHEN e.Type = 'Click' THEN 1 ELSE 0 END) AS Clicks,
    COALESCE(s.DailySpend, 0) AS Spend
FROM dbo.AdEvents e
LEFT JOIN (
    SELECT CAST(OccurredAt AS date) AS SpendDate, SUM(Amount) AS DailySpend
    FROM dbo.SpendEntries
    WHERE OccurredAt >= @from1 AND OccurredAt < DATEADD(day, 1, @to1)
    GROUP BY CAST(OccurredAt AS date)
) s ON CAST(e.OccurredAt AS date) = s.SpendDate
WHERE e.OccurredAt >= @from1 AND e.OccurredAt < DATEADD(day, 1, @to1)
GROUP BY CAST(e.OccurredAt AS date), s.DailySpend
ORDER BY [Date];
GO

-- Stage C: Using DailyCampaignStats summary table
DECLARE @from1s datetime2 = '2026-09-01', @to1s datetime2 = '2026-11-28';

SELECT
    CAST(d.Date AS date) AS [Date],
    SUM(d.Impressions) AS Impressions,
    SUM(d.Clicks) AS Clicks,
    COALESCE(s.DailySpend, 0) AS Spend
FROM dbo.DailyCampaignStats d
LEFT JOIN (
    SELECT CAST(OccurredAt AS date) AS SpendDate, SUM(Amount) AS DailySpend
    FROM dbo.SpendEntries
    WHERE OccurredAt >= @from1s AND OccurredAt < DATEADD(day, 1, @to1s)
    GROUP BY CAST(OccurredAt AS date)
) s ON CAST(d.Date AS date) = s.SpendDate
WHERE d.Date >= @from1s AND d.Date < DATEADD(day, 1, @to1s)
GROUP BY CAST(d.Date AS date), s.DailySpend
ORDER BY [Date];
GO

-- ============================================================
-- Query 2: Channel Comparison (metrics grouped by channel)
-- ============================================================

-- Stage A: Raw events baseline
DECLARE @from2 datetime2 = '2026-09-01', @to2 datetime2 = '2026-11-28';

SELECT
    c.Channel,
    COUNT(CASE WHEN e.Type = 'Impression' THEN 1 END) AS Impressions,
    COUNT(CASE WHEN e.Type = 'Click' THEN 1 END) AS Clicks,
    COALESCE(sp.ChannelSpend, 0) AS Spend,
    SUM(CASE WHEN e.Type = 'Conversion' THEN e.Revenue ELSE 0 END) AS Revenue
FROM dbo.AdEvents e
JOIN dbo.Campaigns c ON c.TenantId = e.TenantId AND c.Id = e.CampaignId
LEFT JOIN (
    SELECT se.CampaignId, SUM(se.Amount) AS ChannelSpend
    FROM dbo.SpendEntries se
    WHERE se.OccurredAt >= @from2 AND se.OccurredAt < DATEADD(day, 1, @to2)
    GROUP BY se.CampaignId
) sp ON sp.CampaignId = c.Id
WHERE e.OccurredAt >= @from2 AND e.OccurredAt < DATEADD(day, 1, @to2)
GROUP BY c.Channel, sp.ChannelSpend
ORDER BY c.Channel;
GO

-- Stage C: Using DailyCampaignStats summary table
DECLARE @from2s datetime2 = '2026-09-01', @to2s datetime2 = '2026-11-28';

SELECT
    c.Channel,
    SUM(d.Impressions) AS Impressions,
    SUM(d.Clicks) AS Clicks,
    COALESCE(sp.ChannelSpend, 0) AS Spend
FROM dbo.DailyCampaignStats d
JOIN dbo.Campaigns c ON c.TenantId = d.TenantId AND c.Id = d.CampaignId
LEFT JOIN (
    SELECT se.CampaignId, SUM(se.Amount) AS ChannelSpend
    FROM dbo.SpendEntries se
    WHERE se.OccurredAt >= @from2s AND se.OccurredAt < DATEADD(day, 1, @to2s)
    GROUP BY se.CampaignId
) sp ON sp.CampaignId = c.Id
WHERE d.Date >= @from2s AND d.Date < DATEADD(day, 1, @to2s)
GROUP BY c.Channel, sp.ChannelSpend
ORDER BY c.Channel;
GO

-- ============================================================
-- Query 3: Top Campaigns by ROAS (with pagination)
-- ============================================================

-- Stage A: Raw events baseline
DECLARE @from3 datetime2 = '2026-09-01', @to3 datetime2 = '2026-11-28';
DECLARE @page3 int = 1, @pageSize3 int = 20;

SELECT
    c.Id,
    c.Name,
    c.Channel,
    c.Status,
    c.Budget,
    c.Spent,
    COALESCE(stats.Impressions, 0) AS Impressions,
    COALESCE(stats.Clicks, 0) AS Clicks,
    COALESCE(rev.Revenue, 0) AS Revenue,
    CASE WHEN c.Spent > 0 THEN COALESCE(rev.Revenue, 0) / c.Spent ELSE NULL END AS ROAS
FROM dbo.Campaigns c
LEFT JOIN (
    SELECT e.CampaignId,
        SUM(CASE WHEN e.Type = 'Impression' THEN 1 ELSE 0 END) AS Impressions,
        SUM(CASE WHEN e.Type = 'Click' THEN 1 ELSE 0 END) AS Clicks
    FROM dbo.AdEvents e
    WHERE e.OccurredAt >= @from3 AND e.OccurredAt < DATEADD(day, 1, @to3)
      AND e.CampaignId IS NOT NULL
    GROUP BY e.CampaignId
) stats ON stats.CampaignId = c.Id
LEFT JOIN (
    SELECT ac.CampaignId, SUM(ac.Revenue) AS Revenue
    FROM dbo.AttributionCredits ac
    WHERE ac.Model = 'LastTouch'
    GROUP BY ac.CampaignId
) rev ON rev.CampaignId = c.Id
ORDER BY ROAS DESC
OFFSET (@page3 - 1) * @pageSize3 ROWS
FETCH NEXT @pageSize3 ROWS ONLY;
GO

-- Stage C: Using DailyCampaignStats summary table
DECLARE @from3s datetime2 = '2026-09-01', @to3s datetime2 = '2026-11-28';
DECLARE @page3s int = 1, @pageSize3s int = 20;

SELECT
    c.Id,
    c.Name,
    c.Channel,
    c.Status,
    c.Budget,
    c.Spent,
    COALESCE(stats.Impressions, 0) AS Impressions,
    COALESCE(stats.Clicks, 0) AS Clicks,
    COALESCE(rev.Revenue, 0) AS Revenue,
    CASE WHEN c.Spent > 0 THEN COALESCE(rev.Revenue, 0) / c.Spent ELSE NULL END AS ROAS
FROM dbo.Campaigns c
LEFT JOIN (
    SELECT d.CampaignId,
        SUM(d.Impressions) AS Impressions,
        SUM(d.Clicks) AS Clicks
    FROM dbo.DailyCampaignStats d
    WHERE d.Date >= @from3s AND d.Date < DATEADD(day, 1, @to3s)
    GROUP BY d.CampaignId
) stats ON stats.CampaignId = c.Id
LEFT JOIN (
    SELECT ac.CampaignId, SUM(ac.Revenue) AS Revenue
    FROM dbo.AttributionCredits ac
    WHERE ac.Model = 'LastTouch'
    GROUP BY ac.CampaignId
) rev ON rev.CampaignId = c.Id
ORDER BY ROAS DESC
OFFSET (@page3s - 1) * @pageSize3s ROWS
FETCH NEXT @pageSize3s ROWS ONLY;
GO
