using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AdPilot.Application.Abstractions;
using AdPilot.Application.Common;
using AdPilot.Application.Dtos;
using AdPilot.Application.Settings;
using AdPilot.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AdPilot.Application.Assistant;

public sealed record ModelMessage(string Role, string Content);

public sealed record ModelTool(string Name, string Description, string ParametersJson);

public sealed record ModelRequest(
    string SystemPrompt, IReadOnlyList<ModelMessage> Messages, IReadOnlyList<ModelTool> Tools);

public sealed record ModelToolCall(string Name, string ArgumentsJson);

public sealed record ModelTurn(string? Text, IReadOnlyList<ModelToolCall> Calls);

/// <summary>
/// Optional model adapter. The default build has no implementation wired, so
/// Guided mode is the only mode that can run. A fake implementation is used in
/// tests to prove the tool loop, bad arguments, call cap and timeout handling.
/// </summary>
public interface IModelClient
{
    string Name { get; }
    Task<ModelTurn> CompleteAsync(ModelRequest request, CancellationToken ct);
}

/// <summary>
/// Read-only assistant. Guided mode is offline intent matching with fixed
/// templates; model mode may only choose tools and write a short explanation.
/// Numeric values always come from server-built cards.
/// </summary>
public sealed partial class AssistantService(
    AssistantTools tools,
    IOptions<AssistantOptions> options,
    ILogger<AssistantService> logger,
    IModelClient? modelClient = null)
{
    public const int MaxMessageLength = 1000;
    public const int MaxHistoryMessages = 10;
    public const int MaxToolCalls = 5;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public static readonly string[] SuggestedQuestions =
    [
        "How did we do in the last 30 days?",
        "Which campaigns are paused?",
        "Which channel has the best ROAS?",
        "Where could budget move?",
    ];

    public async Task<AssistantChatResponse> ChatAsync(
        AssistantChatRequest request, string correlationId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Message))
        {
            throw AppException.Validation("A message is required.", "message");
        }

        if (request.Message.Length > MaxMessageLength)
        {
            throw AppException.Validation($"Messages are limited to {MaxMessageLength} characters.", "message");
        }

        var history = ValidateHistory(request.History);
        var filters = request.Filters;
        var mode = options.Value.Mode;
        var wantsModel = string.Equals(mode, "model", StringComparison.OrdinalIgnoreCase) && modelClient is not null;

        if (wantsModel)
        {
            var modelResponse = await TryModelAsync(request.Message, history, filters, correlationId, ct);
            if (modelResponse is not null)
            {
                return modelResponse;
            }
        }

        return await GuidedAsync(request.Message, history, filters, correlationId, ct);
    }

    private static List<ModelMessage> ValidateHistory(IReadOnlyList<AssistantHistoryMessage>? history)
    {
        var result = new List<ModelMessage>();
        foreach (var message in history ?? [])
        {
            var role = message.Role?.Trim().ToLowerInvariant();
            if (role is not ("user" or "assistant"))
            {
                throw AppException.Validation("History roles must be user or assistant.", "history");
            }

            var content = message.Content?.Trim() ?? string.Empty;
            if (content.Length == 0)
            {
                continue;
            }

            result.Add(new ModelMessage(role, content[..Math.Min(content.Length, MaxMessageLength)]));
        }

        return result.TakeLast(MaxHistoryMessages).ToList();
    }

    private async Task<AssistantChatResponse> GuidedAsync(
        string message, List<ModelMessage> history, AssistantFilters? filters,
        string correlationId, CancellationToken ct)
    {
        var intent = MatchIntent(message);
        if (intent.Tool is null)
        {
            // Every reply carries a visual: unsupported questions still show the read-only
            // snapshot so the person sees real numbers while learning what can be asked.
            IReadOnlyList<AssistantCard> snapshot = [];
            try
            {
                snapshot = (await tools.ExecuteAsync("get_dashboard_summary", new Dictionary<string, object?>(), filters, ct)).Cards;
            }
            catch (AppException)
            {
                // A bad filter must not hide the explanation.
            }

            var text = intent.Answer
                ?? "I can only answer questions about your campaigns, spend, revenue, attribution and budget. "
                + "I cannot create, edit, delete, spend, retry or recalculate anything.";
            return new AssistantChatResponse(
                snapshot.Count > 0 ? text + " Here is your current snapshot meanwhile." : text,
                snapshot, Assumptions(filters), "guided", correlationId, SuggestedQuestions);
        }

        var result = await tools.ExecuteAsync(intent.Tool, intent.Arguments, filters, ct);
        var answer = result.Clarification is null
            ? (intent.Answer is null ? result.Summary : $"{intent.Answer} {result.Summary}")
            : result.Summary;

        return new AssistantChatResponse(
            answer,
            result.Cards,
            Assumptions(filters),
            "guided",
            correlationId,
            SuggestedQuestions,
            result.Clarification);
    }

    private async Task<AssistantChatResponse?> TryModelAsync(
        string message, List<ModelMessage> history, AssistantFilters? filters,
        string correlationId, CancellationToken ct)
    {
        var systemPrompt =
            "You are AdPilot's read-only assistant. Answer only with facts returned by the provided tools. "
            + "Never invent numbers, never estimate, and never claim why performance changed. "
            + "You cannot create, edit, delete, spend, retry or recalculate. "
            + "Keep the answer under 90 words and do not repeat figures; the server shows data cards. "
            + "If a question is unsupported, say what you can help with.";

        var messages = new List<ModelMessage>(history) { new("user", message) };
        var cards = new List<AssistantCard>();
        var facts = new Dictionary<string, string>();
        var calls = 0;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);

        try
        {
            while (calls < MaxToolCalls)
            {
                var turn = await modelClient!.CompleteAsync(
                    new ModelRequest(systemPrompt, messages, ToolCatalogue()), timeout.Token);

                if (turn.Calls.Count == 0 || turn.Text is not null)
                {
                    if (turn.Text is null || !NumbersSupported(turn.Text, facts))
                    {
                        return null;
                    }

                    return new AssistantChatResponse(
                        turn.Text.Trim(), cards, Assumptions(filters), "model", correlationId,
                        SuggestedQuestions);
                }

                foreach (var call in turn.Calls)
                {
                    if (calls >= MaxToolCalls)
                    {
                        break;
                    }

                    calls++;
                    var started = Stopwatch.GetTimestamp();
                    ToolResult result;
                    try
                    {
                        result = await tools.ExecuteAsync(
                            call.Name, ParseArguments(call.ArgumentsJson), filters, timeout.Token);
                    }
                    catch (AppException ex)
                    {
                        logger.LogInformation(
                            "Assistant tool {Tool} failed: {Outcome} in {Duration}ms",
                            call.Name, ex.Title, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                        return null;
                    }

                    logger.LogInformation(
                        "Assistant tool {Tool} {Outcome} in {Duration}ms",
                        call.Name, result.Clarification is null ? "ok" : "clarification",
                        Stopwatch.GetElapsedTime(started).TotalMilliseconds);

                    cards.AddRange(result.Cards);
                    foreach (var fact in result.Facts)
                    {
                        facts[fact.Key] = fact.Value;
                    }

                    messages.Add(new ModelMessage("assistant", $"[tool:{call.Name}]"));
                    messages.Add(new ModelMessage("tool", Truncate(result.Summary, 1200)));

                    if (result.Clarification is not null)
                    {
                        return new AssistantChatResponse(
                            result.Summary, cards, Assumptions(filters), "model", correlationId,
                            SuggestedQuestions, result.Clarification);
                    }
                }
            }

            // More tool calls than the cap: reject the model turn and use Guided mode.
            logger.LogInformation("Assistant model exceeded {Cap} tool calls; falling back", MaxToolCalls);
            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogInformation("Assistant model timed out after {Seconds}s; falling back", Timeout.TotalSeconds);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Assistant model failed ({Type}); falling back", ex.GetType().Name);
            return null;
        }
    }

    private static IReadOnlyList<ModelTool> ToolCatalogue() =>
    [
        new("get_dashboard_summary", "Spend, revenue, ROAS and other metrics for a date range.",
            """{"type":"object","properties":{"from":{"type":"string"},"to":{"type":"string"},"advertiserId":{"type":"string"},"channel":{"type":"string"},"model":{"type":"string"}}}"""),
        new("list_campaigns", "Campaigns filtered by status, channel or name.",
            """{"type":"object","properties":{"status":{"type":"string"},"channel":{"type":"string"},"search":{"type":"string"}}}"""),
        new("get_campaign_performance", "One campaign's metrics and trend. Ask for a campaign name.",
            """{"type":"object","properties":{"campaign":{"type":"string"},"from":{"type":"string"},"to":{"type":"string"}}}"""),
        new("compare_channels", "Channel comparison with ROAS.",
            """{"type":"object","properties":{"from":{"type":"string"},"to":{"type":"string"},"advertiserId":{"type":"string"}}}"""),
        new("compare_attribution_models", "Attributed credits and revenue by model.",
            """{"type":"object","properties":{"advertiserId":{"type":"string"},"from":{"type":"string"},"to":{"type":"string"}}}"""),
        new("get_budget_suggestions", "The rule-based budget suggestion and its inputs.",
            """{"type":"object","properties":{"advertiserId":{"type":"string"},"model":{"type":"string"}}}"""),
        new("explain_metric", "Fixed definition and formula for a metric.",
            """{"type":"object","properties":{"metric":{"type":"string"}},"required":["metric"]}"""),
    ];

    private static Dictionary<string, object?> ParseArguments(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw AppException.Validation("Tool arguments must be a JSON object.");
        }

        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            result[property.Name] = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString(),
                JsonValueKind.Number => property.Value.GetDecimal(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null => null,
                _ => throw AppException.Validation($"Unsupported argument value for {property.Name}."),
            };
        }

        return result;
    }

    /// <summary>
    /// A model answer may not introduce figures the tools did not return. Every
    /// number in the text must appear in the tool facts.
    /// </summary>
    public static bool NumbersSupported(string text, IReadOnlyDictionary<string, string> facts)
    {
        var numbers = NumberPattern().Matches(text).Select(m => m.Value.Replace(",", "")).ToList();
        if (numbers.Count == 0)
        {
            return true;
        }

        var known = facts.Values
            .Select(v => decimal.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out var d)
                ? Math.Round(d, 2).ToString("0.##", CultureInfo.InvariantCulture)
                : v)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var number in numbers)
        {
            if (!decimal.TryParse(number, NumberStyles.Any, CultureInfo.InvariantCulture, out var value))
            {
                continue;
            }

            var normalized = Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);
            if (!known.Contains(normalized) && !known.Contains(number))
            {
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<string> Assumptions(AssistantFilters? filters)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var from = filters?.From ?? today.AddDays(-29);
        var to = filters?.To ?? today;
        var model = EnumText.TryParseModel(filters?.Model, out var parsed) ? parsed.ToApi() : "last-touch";
        return
        [
            $"Dates: {from:dd MMM yyyy} to {to:dd MMM yyyy} (UTC).",
            $"Attribution model: {model}.",
            "Scope: only data your signed-in role can see.",
            "Guided mode: answers use fixed templates and the same services as the REST API.",
        ];
    }

    private static string Truncate(string text, int length) =>
        text.Length <= length ? text : text[..length];

    public sealed record Intent(string? Tool, Dictionary<string, object?> Arguments, string? Answer = null);

    /// <summary>
    /// Offline intent matching. Explicit write or prediction requests are refused
    /// before any data is read, so the assistant can never look like it acted.
    /// </summary>
    public static Intent MatchIntent(string message)
    {
        var text = message.Trim().ToLowerInvariant();
        var args = new Dictionary<string, object?>(StringComparer.Ordinal);

        if ((Regex.IsMatch(text, @"\b(pause|resume|create|delete|edit|update|set|launch|retry|recalculate|optimise|optimize)\b")
                || Regex.IsMatch(text, @"\b(record|log|add)\s+(\w+\s+)?spend\b|\bspend\s+\d"))
            && !text.Contains("budget move")
            && !text.Contains("where could budget"))
        {
            return new Intent(null, args,
                "I am read-only: I cannot create, edit, pause, delete, record spend, retry events or recalculate attribution. "
                + "You can ask for campaign performance, channel ROAS, attribution model differences or budget suggestions.");
        }

        if (Regex.IsMatch(text, @"\b(forecast|predict|why did|why is|why has|root cause)\b"))
        {
            return new Intent(null, args,
                "I do not forecast results or explain why performance changed. I can show the measured metrics and the period they cover.");
        }

        if (Regex.IsMatch(text, @"attribution (model|credit)|last[- ]touch|first[- ]touch")
            && Regex.IsMatch(text, @"linear|first[- ]touch|differ|compare|difference"))
        {
            return new Intent("compare_attribution_models", args);
        }

        if (text.Contains("budget") && Regex.IsMatch(text, @"move|suggest|reallocat|shift|where|unused|increase|decrease"))
        {
            return new Intent("get_budget_suggestions", args);
        }

        var metricMatch = Regex.Match(text, @"\b(ctr|cpc|cpa|roas|roi|conversions|impressions|clicks|spend|revenue)\b");
        if (metricMatch.Success && Regex.IsMatch(text, @"what is|what's|define|meaning|explain|calculated|formula|how is|how do you"))
        {
            args["metric"] = metricMatch.Groups[1].Value;
            return new Intent("explain_metric", args, "Here is the definition:");
        }

        if (text.Contains("campaign") && Regex.IsMatch(text, @"how is|how's|how are|doing|performance|perform|trend|status of"))
        {
            var name = CampaignName(text);
            if (name is not null)
            {
                args["campaign"] = name;
            }

            return new Intent("get_campaign_performance", args);
        }

        // Named campaign without the word "campaign": "performance of X", "how is X doing".
        if (Regex.IsMatch(text, @"performance of|how is .+ doing|how's .+ doing|status of"))
        {
            var name = CampaignName(text);
            if (name is not null)
            {
                args["campaign"] = name;
                return new Intent("get_campaign_performance", args);
            }
        }

        if (text.Contains("campaign") && Regex.IsMatch(text, @"which|list|show|paused|active|draft|completed"))
        {
            if (text.Contains("paused"))
            {
                args["status"] = "Paused";
            }
            else if (text.Contains("active"))
            {
                args["status"] = "Active";
            }
            else if (text.Contains("draft"))
            {
                args["status"] = "Draft";
            }
            else if (text.Contains("completed"))
            {
                args["status"] = "Completed";
            }

            return new Intent("list_campaigns", args);
        }

        if (text.Contains("channel"))
        {
            return new Intent("compare_channels", args);
        }

        if (Regex.IsMatch(text, @"how did we do|summary|overview|last \d+ days|last month|this month|how are we doing|total spend|total revenue|roas|spend|revenue|impressions|clicks|conversions|performance"))
        {
            return new Intent("get_dashboard_summary", args);
        }

        return new Intent(null, args);
    }

    private static string? CampaignName(string text)
    {
        var name = Regex.Replace(text, @"^(how is|how's|how are|show me|tell me about|what about)\s+", "");
        name = Regex.Replace(name, @"^(the\s+)?performance of\s+|^status of\s+", "");
        name = Regex.Replace(name, @"\s+(doing|performing|performance|trend|status)\??$", "");
        name = Regex.Replace(name, @"\s+campaign\??$", "");
        name = name.Trim(' ', '?', '.', '"', '\'');
        return name.Length is > 0 and <= 120 ? name : null;
    }

    [GeneratedRegex(@"\d[\d,]*(?:\.\d+)?", RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();
}
