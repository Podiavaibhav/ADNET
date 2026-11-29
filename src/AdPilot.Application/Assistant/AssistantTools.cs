using System.Globalization;
using System.Text.Json;
using AdPilot.Application.Abstractions;
using AdPilot.Application.Common;
using AdPilot.Application.Dtos;
using AdPilot.Application.Services;
using AdPilot.Domain;
using Microsoft.EntityFrameworkCore;

namespace AdPilot.Application.Assistant;

public sealed record ToolResult(
    string Tool,
    string Summary,
    IReadOnlyList<AssistantCard> Cards,
    IReadOnlyDictionary<string, string> Facts,
    string? Clarification = null);

/// <summary>
/// The seven read-only tools. They call the same application services as the
/// REST API and never accept a tenant or user id: scope comes from the
/// authenticated request, exactly like a controller.
/// </summary>
public sealed class AssistantTools(
    AnalyticsService analytics,
    CampaignService campaigns,
    AttributionService attribution,
    ITenantScope scope,
    IClock clock,
    IAdPilotDbContext db)
{
    public static readonly string[] ToolNames =
    [
        "get_dashboard_summary",
        "list_campaigns",
        "get_campaign_performance",
        "compare_channels",
        "compare_attribution_models",
        "get_budget_suggestions",
        "explain_metric",
    ];

    public async Task<ToolResult> ExecuteAsync(
        string tool, IReadOnlyDictionary<string, object?> args, AssistantFilters? filters, CancellationToken ct)
    {
        if (!ToolNames.Contains(tool))
        {
            throw AppException.Validation($"Unknown tool '{tool}'.");
        }

        return tool switch
        {
            "get_dashboard_summary" => await DashboardAsync(args, filters, ct),
            "list_campaigns" => await ListCampaignsAsync(args, ct),
            "get_campaign_performance" => await CampaignPerformanceAsync(args, filters, ct),
            "compare_channels" => await CompareChannelsAsync(args, filters, ct),
            "compare_attribution_models" => await CompareModelsAsync(args, filters, ct),
            "get_budget_suggestions" => await BudgetSuggestionsAsync(args, filters, ct),
            _ => ExplainMetric(args),
        };
    }

    private async Task<ToolResult> DashboardAsync(
        IReadOnlyDictionary<string, object?> args, AssistantFilters? filters, CancellationToken ct)
    {
        var (from, to) = Range(filters);
        var model = Model(filters, args);
        var channel = Channel(args.GetValueOrDefault("channel") as string ?? filters?.Channel);
        var advertiserId = GuidArg(args, "advertiserId") ?? filters?.AdvertiserId;

        var dashboard = await analytics.GetDashboardAsync(
            new DashboardRequest(from, to, advertiserId, channel, model), ct);

        var m = dashboard.Totals.Current;
        return new ToolResult(
            "get_dashboard_summary",
            $"Between {from:dd MMM yyyy} and {to:dd MMM yyyy}, spend was {Money(m.Spend)} on {m.Impressions:N0} impressions "
            + $"and {m.Clicks:N0} clicks, with {m.Conversions:N0} attributed conversions and {Money(m.Revenue)} attributed revenue. "
            + $"ROAS is {Ratio(m.Roas)}.",
            [
                Card("metrics", $"{from:dd MMM} – {to:dd MMM yyyy}",
                    dashboard.AdvertiserName ?? "All advertisers, " + dashboard.Model,
                    Rows(
                        ("Spend", Money(m.Spend), null),
                        ("Revenue", Money(m.Revenue), "Attributed, " + dashboard.Model),
                        ("ROAS", Ratio(m.Roas), "Revenue ÷ spend"),
                        ("Conversions", m.Conversions.ToString("N0"), null),
                        ("Clicks", m.Clicks.ToString("N0"), $"CTR {Percent(m.Ctr)}"),
                        ("Impressions", m.Impressions.ToString("N0"), null)),
                    [
                        Chart("line", "Spend and revenue by UTC day", "INR",
                            dashboard.Trend.Select(t => t.Date.ToString("dd MMM", CultureInfo.InvariantCulture)),
                            $"Daily spend and {dashboard.Model} revenue, {from:dd MMM} to {to:dd MMM yyyy}.",
                            ("Spend", dashboard.Trend.Select(t => t.Spend)),
                            ("Revenue", dashboard.Trend.Select(t => t.Revenue))),
                        Chart("funnel", "Delivery funnel", null,
                            ["Impressions", "Clicks", "Conversions"],
                            "Impressions, clicks and attributed conversions for the range.",
                            ("Count", new decimal[] { m.Impressions, m.Clicks, m.Conversions })),
                        Chart("donut", "Spend share by channel", "INR",
                            dashboard.Channels.Select(c => c.Channel),
                            "Share of spend by channel.",
                            ("Spend", dashboard.Channels.Select(c => c.Spend))),
                    ]),
            ],
            Facts(
                ("spend", m.Spend), ("revenue", m.Revenue), ("roas", m.Roas),
                ("conversions", m.Conversions), ("clicks", m.Clicks), ("impressions", m.Impressions)));
    }

    private async Task<ToolResult> ListCampaignsAsync(
        IReadOnlyDictionary<string, object?> args, CancellationToken ct)
    {
        var status = args.GetValueOrDefault("status") as string;
        var channel = args.GetValueOrDefault("channel") as string;
        var search = args.GetValueOrDefault("search") as string;

        var page = await campaigns.ListAsync(
            1, 20, search, null, channel, status, null, null, "spend", "desc", ct);

        var label = status is null ? "Campaigns" : $"{status} campaigns";
        return new ToolResult(
            "list_campaigns",
            page.Items.Count == 0
                ? "No campaigns match that filter."
                : $"{page.Total} campaign(s) match. " + string.Join("; ", page.Items.Take(5).Select(
                    c => $"{c.Name} is {c.Status} on {c.Channel} with {Money(c.Spent)} of {Money(c.Budget)} spent")),
            [
                Card("campaigns", label, $"{page.Total} matching",
                    page.Items.Select(c => (
                        c.Name,
                        c.Status,
                        (string?)$"{c.Channel} · {Money(c.Spent)} of {Money(c.Budget)}")).ToList(),
                    [
                        Chart("hbar", "Budget used", "INR",
                            page.Items.Take(10).Select(c => c.Name),
                            "Spent against budget for each listed campaign.",
                            ("Spent", page.Items.Take(10).Select(c => c.Spent)),
                            ("Budget", page.Items.Take(10).Select(c => c.Budget))),
                    ]),
            ],
            Facts(("count", page.Total), ("spend", page.Items.Sum(c => c.Spent)), ("budget", page.Items.Sum(c => c.Budget))));
    }

    private async Task<ToolResult> CampaignPerformanceAsync(
        IReadOnlyDictionary<string, object?> args, AssistantFilters? filters, CancellationToken ct)
    {
        var name = args.GetValueOrDefault("campaign") as string;
        var idArg = GuidArg(args, "campaignId");
        Guid campaignId;

        if (idArg is { } id)
        {
            campaignId = id;
        }
        else if (string.IsNullOrWhiteSpace(name))
        {
            return new ToolResult("get_campaign_performance",
                "Which campaign do you mean? Name one of your campaigns and I will show its metrics.",
                [], new Dictionary<string, string>(), "Which campaign should I look at?");
        }
        else
        {
            var access = AccessScope.From(scope);
            var matches = await access.Campaigns(db)
                .Where(c => c.Name.Contains(name.Trim()))
                .Select(c => new { c.Id, c.Name })
                .Take(5)
                .ToListAsync(ct);
            if (matches.Count == 0)
            {
                return new ToolResult("get_campaign_performance",
                    $"I could not find a campaign matching \"{name}\" in your scope.",
                    [], new Dictionary<string, string>());
            }

            if (matches.Count > 1)
            {
                return new ToolResult("get_campaign_performance",
                    $"\"{name}\" matches more than one campaign: " + string.Join(", ", matches.Select(m => m.Name))
                    + ". Which one do you mean?",
                    [], new Dictionary<string, string>(),
                    "Which of these campaigns do you mean? " + string.Join(", ", matches.Select(m => m.Name)));
            }

            campaignId = matches[0].Id;
        }

        var (from, to) = Range(filters);
        var performance = await analytics.GetCampaignPerformanceAsync(
            campaignId, from, to, Model(filters, args), ct);
        var c = performance.Campaign;
        var m = performance.Metrics;

        return new ToolResult(
            "get_campaign_performance",
            $"{c.Name} is {c.Status}. In the selected range it spent {Money(m.Spend)} and returned {Money(m.Revenue)} "
            + $"({m.Conversions:N0} attributed conversions), ROAS {Ratio(m.Roas)}.",
            [
                Card("campaign", c.Name, $"{c.Channel} · {c.Status} · {from:dd MMM} – {to:dd MMM yyyy}",
                    Rows(
                        ("Spend", Money(m.Spend), $"{c.BudgetUsedPercent:0.0}% of budget"),
                        ("Revenue", Money(m.Revenue), performance.Model),
                        ("ROAS", Ratio(m.Roas), "Revenue ÷ spend"),
                        ("Conversions", m.Conversions.ToString("N0"), null),
                        ("Clicks", m.Clicks.ToString("N0"), $"CTR {Percent(m.Ctr)}"),
                        ("CPA", Money(m.Cpa), "Spend ÷ conversions")),
                    [
                        Chart("line", "Daily spend and revenue", "INR",
                            performance.Trend.Select(t => t.Date.ToString("dd MMM", CultureInfo.InvariantCulture)),
                            $"Daily spend and {performance.Model} revenue for {c.Name}.",
                            ("Spend", performance.Trend.Select(t => t.Spend)),
                            ("Revenue", performance.Trend.Select(t => t.Revenue))),
                        Chart("funnel", "Delivery funnel", null,
                            ["Impressions", "Clicks", "Conversions"],
                            "Impressions, clicks and attributed conversions for this campaign.",
                            ("Count", new decimal[] { m.Impressions, m.Clicks, m.Conversions })),
                    ]),
            ],
            Facts(("spend", m.Spend), ("revenue", m.Revenue), ("roas", m.Roas),
                ("conversions", m.Conversions), ("clicks", m.Clicks)));
    }

    private async Task<ToolResult> CompareChannelsAsync(
        IReadOnlyDictionary<string, object?> args, AssistantFilters? filters, CancellationToken ct)
    {
        var (from, to) = Range(filters);
        var dashboard = await analytics.GetDashboardAsync(
            new DashboardRequest(from, to, GuidArg(args, "advertiserId") ?? filters?.AdvertiserId,
                Channel(args.GetValueOrDefault("channel") as string ?? filters?.Channel), Model(filters, args)), ct);

        if (dashboard.Channels.Count == 0)
        {
            return new ToolResult("compare_channels", "No channel data in that range.",
                [], new Dictionary<string, string>());
        }

        var best = dashboard.Channels.Where(c => c.Roas is not null).OrderByDescending(c => c.Roas).FirstOrDefault();
        return new ToolResult(
            "compare_channels",
            (best is null ? "No channel has a ROAS yet" : $"{best.Channel} has the highest ROAS at {Ratio(best.Roas)}")
            + $". The table compares {dashboard.Channels.Count} channels for {from:dd MMM} – {to:dd MMM yyyy}.",
            [
                Card("channels", "Channel comparison", $"{dashboard.Model} attribution · {from:dd MMM} – {to:dd MMM}",
                    dashboard.Channels.Select(c => (
                        c.Channel, Ratio(c.Roas),
                        (string?)$"{Money(c.Spend)} spend · {Money(c.Revenue)} revenue · CTR {Percent(c.Ctr)}")).ToList(),
                    [
                        Chart("bar", "ROAS by channel", "x",
                            dashboard.Channels.Select(c => c.Channel),
                            "Return on ad spend for each channel.",
                            ("ROAS", dashboard.Channels.Select(c => c.Roas ?? 0m))),
                        Chart("bar", "Spend and revenue by channel", "INR",
                            dashboard.Channels.Select(c => c.Channel),
                            "Spend beside attributed revenue for each channel.",
                            ("Spend", dashboard.Channels.Select(c => c.Spend)),
                            ("Revenue", dashboard.Channels.Select(c => c.Revenue))),
                    ]),
            ],
            ChannelFacts(dashboard.Channels));
    }

    private async Task<ToolResult> CompareModelsAsync(
        IReadOnlyDictionary<string, object?> args, AssistantFilters? filters, CancellationToken ct)
    {
        var (from, to) = Range(filters);
        var advertiserId = GuidArg(args, "advertiserId") ?? filters?.AdvertiserId;
        if (advertiserId is null)
        {
            var access = AccessScope.From(scope);
            var options = await access.Advertisers(db).Select(a => new { a.Id, a.Name }).Take(6).ToListAsync(ct);
            if (options.Count == 1)
            {
                advertiserId = options[0].Id;
            }
            else
            {
                return new ToolResult("compare_attribution_models",
                    "Attribution is calculated per advertiser. Which advertiser do you mean? "
                    + string.Join(", ", options.Select(o => o.Name)) + ".",
                    [], new Dictionary<string, string>(),
                    "Which advertiser should I compare models for?");
            }
        }

        var results = await attribution.ResultsAsync(advertiserId.Value, from, to, ct);
        return new ToolResult(
            "compare_attribution_models",
            "Attributed revenue by model: " + string.Join(", ", results.Models.Select(
                m => $"{m.Model} {Money(m.Revenue)} across {m.Conversions:N0} conversions"))
            + $". {results.Models.FirstOrDefault()?.UnattributedConversions:N0} conversions have no eligible click.",
            [
                Card("attribution", "Attribution model comparison", $"{from:dd MMM} – {to:dd MMM yyyy}",
                    results.Models.Select(m => (
                        m.Model, Money(m.Revenue),
                        (string?)$"{m.Conversions:N0} conversions · unattributed {m.UnattributedConversions:N0}")).ToList(),
                    [
                        Chart("bar", "Attributed revenue by model", "INR",
                            results.Models.Select(m => m.Model),
                            "Attributed revenue and unattributed revenue under each model.",
                            ("Attributed", results.Models.Select(m => m.Revenue)),
                            ("Unattributed", results.Models.Select(m => m.UnattributedRevenue))),
                    ]),
            ],
            ModelFacts(results.Models));
    }

    private async Task<ToolResult> BudgetSuggestionsAsync(
        IReadOnlyDictionary<string, object?> args, AssistantFilters? filters, CancellationToken ct)
    {
        var advertiserId = GuidArg(args, "advertiserId") ?? filters?.AdvertiserId;
        if (advertiserId is null)
        {
            var access = AccessScope.From(scope);
            var options = await access.Advertisers(db).Select(a => new { a.Id, a.Name }).Take(6).ToListAsync(ct);
            if (options.Count == 1)
            {
                advertiserId = options[0].Id;
            }
            else
            {
                return new ToolResult("get_budget_suggestions",
                    "Budget suggestions are per advertiser. Which advertiser do you mean? "
                    + string.Join(", ", options.Select(o => o.Name)) + ".",
                    [], new Dictionary<string, string>(),
                    "Which advertiser should I check for budget moves?");
            }
        }

        var suggestion = await analytics.GetBudgetSuggestionsAsync(
            advertiserId.Value, Model(filters, args), ct);

        return new ToolResult(
            "get_budget_suggestions",
            suggestion.Reason ?? "No suggestion.",
            [
                Card("budget", "Budget suggestion", suggestion.HasSuggestion ? "Rule-based · nothing applied" : "No move",
                    suggestion.HasSuggestion
                        ? Rows(
                            ("From", suggestion.FromCampaignName ?? "—", $"ROAS {Ratio(suggestion.LowestRoas)}"),
                            ("To", suggestion.ToCampaignName ?? "—", $"ROAS {Ratio(suggestion.HighestRoas)}"),
                            ("Move", Money(suggestion.MoveAmount), "10% of unused budget"))
                        : Rows(("Result", "No move", suggestion.Reason)),
                    [
                        Chart("hbar", "Last-touch ROAS by active campaign", "x",
                            suggestion.Inputs.Select(i => i.Name),
                            "ROAS of each campaign the rule compared.",
                            ("ROAS", suggestion.Inputs.Select(i => i.Roas ?? 0m))),
                    ]),
            ],
            Facts(("move", suggestion.MoveAmount), ("lowest", suggestion.LowestRoas), ("highest", suggestion.HighestRoas)));
    }

    private static ToolResult ExplainMetric(IReadOnlyDictionary<string, object?> args)
    {
        var metric = (args.GetValueOrDefault("metric") as string ?? "roas").Trim().ToLowerInvariant();
        var (definition, formula) = metric switch
        {
            "ctr" => ("Click-through rate: the share of impressions that were clicked.", "CTR = clicks ÷ impressions"),
            "cpc" => ("Cost per click: average spend for each click.", "CPC = spend ÷ clicks"),
            "cpa" => ("Cost per acquisition: average spend for each attributed conversion.", "CPA = spend ÷ attributed conversions"),
            "roas" => ("Return on ad spend: attributed revenue per unit of spend.", "ROAS = revenue ÷ spend"),
            "roi" => ("Return on investment: profit as a share of spend.", "ROI = (revenue − spend) ÷ spend"),
            "conversions" => ("Attributed conversions: conversion events credited to at least one click.", "Count of conversions with attribution credit"),
            "impressions" => ("Impressions: times an ad was shown, counted per UTC day.", "Sum of daily impressions"),
            "clicks" => ("Clicks: click events accepted for an owned campaign.", "Sum of daily clicks"),
            "spend" => ("Spend: money recorded in the spend ledger only.", "Sum of spend entries"),
            "revenue" => ("Revenue: conversion revenue allocated by the attribution model.", "Sum of attribution credits"),
            _ => ("", ""),
        };

        if (definition.Length == 0)
        {
            return new ToolResult("explain_metric",
                $"I can explain CTR, CPC, CPA, ROAS, ROI, spend, revenue, impressions, clicks and conversions. \"{metric}\" is not one of them.",
                [], new Dictionary<string, string>());
        }

        return new ToolResult("explain_metric", $"{definition} {formula}.",
            [
                Card("definition", metric.ToUpperInvariant(), "Definition", Rows(("Formula", formula, definition)),
                [
                    new AssistantChart("formula", formula, null, [formula], [], definition),
                ]),
            ],
            new Dictionary<string, string>());
    }

    private static AssistantCard Card(
        string type, string title, string? subtitle,
        IEnumerable<(string Label, string Value, string? Detail)> rows,
        IReadOnlyList<AssistantChart>? charts = null) =>
        new(type, title, subtitle,
            rows.Select(r => new AssistantCardRow(r.Label, r.Value, r.Detail)).ToList(),
            charts);

    private static AssistantChart Chart(
        string kind, string title, string? unit, IEnumerable<string> labels,
        string? summary = null, params (string Name, IEnumerable<decimal> Values)[] series) =>
        new(kind, title, unit, labels.ToList(),
            series.Select(x => new AssistantSeries(x.Name, x.Values.ToList())).ToList(), summary);

    private static List<(string Label, string Value, string? Detail)> Rows(
        params (string Label, string Value, string? Detail)[] rows) => rows.ToList();

    private static Dictionary<string, string> Facts(params (string Key, object? Value)[] values) =>
        values.Where(v => v.Value is not null)
            .ToDictionary(v => v.Key, v => Convert.ToString(v.Value, CultureInfo.InvariantCulture) ?? "");

    private static Dictionary<string, string> ChannelFacts(IEnumerable<ChannelRow> channels)
    {
        var facts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var channel in channels)
        {
            facts[$"{channel.Channel}.spend"] = channel.Spend.ToString(CultureInfo.InvariantCulture);
            facts[$"{channel.Channel}.revenue"] = channel.Revenue.ToString(CultureInfo.InvariantCulture);
            if (channel.Roas is { } roas)
            {
                facts[$"{channel.Channel}.roas"] = roas.ToString(CultureInfo.InvariantCulture);
            }
        }

        return facts;
    }

    private static Dictionary<string, string> ModelFacts(IEnumerable<ModelSummary> models)
    {
        var facts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var model in models)
        {
            facts[$"{model.Model}.revenue"] = model.Revenue.ToString(CultureInfo.InvariantCulture);
            facts[$"{model.Model}.conversions"] = model.Conversions.ToString(CultureInfo.InvariantCulture);
        }

        return facts;
    }

    private (DateOnly From, DateOnly To) Range(AssistantFilters? filters)
    {
        var today = DateOnly.FromDateTime(clock.UtcNow);
        var from = filters?.From ?? today.AddDays(-29);
        var to = filters?.To ?? today;
        if (to < from)
        {
            throw AppException.Validation("The end date cannot precede the start date.");
        }

        if (to.DayNumber - from.DayNumber + 1 > 366)
        {
            throw AppException.Validation("Ranges are at most 366 days.");
        }

        return (from, to);
    }

    private static AttributionModel Model(AssistantFilters? filters, IReadOnlyDictionary<string, object?> args)
    {
        var text = args.GetValueOrDefault("model") as string ?? filters?.Model;
        return EnumText.TryParseModel(text, out var parsed) ? parsed : AttributionModel.LastTouch;
    }

    private static Channel? Channel(string? text) =>
        EnumText.TryParseChannel(text, out var channel) ? channel : null;

    private static Guid? GuidArg(IReadOnlyDictionary<string, object?> args, string key)
    {
        var value = args.GetValueOrDefault(key);
        return value switch
        {
            Guid guid => guid,
            string text when Guid.TryParse(text, out var parsed) => parsed,
            JsonElement { ValueKind: JsonValueKind.String } element
                when Guid.TryParse(element.GetString(), out var parsed) => parsed,
            _ => null,
        };
    }

    public static string Money(decimal? value) =>
        value is null ? "—" : "₹" + value.Value.ToString("N0", CultureInfo.GetCultureInfo("en-IN"));

    public static string Ratio(decimal? value) =>
        value is null ? "—" : value.Value.ToString("0.00", CultureInfo.InvariantCulture) + "×";

    public static string Percent(decimal? value) =>
        value is null ? "—" : (value.Value * 100m).ToString("0.00", CultureInfo.InvariantCulture) + "%";
}
