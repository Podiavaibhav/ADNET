using AdPilot.Application.Assistant;
using AdPilot.Application.Settings;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AdPilot.Infrastructure.Assistant;

/// <summary>
/// Minimal OpenAI-compatible <see cref="IChatClient"/>. It is only constructed
/// when the owner configures model mode; the default build has no provider.
/// </summary>
public sealed class OpenAiCompatibleChatClient(
    HttpClient http,
    IOptions<AssistantOptions> settings) : IChatClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var modelSettings = settings.Value;
        var payload = new
        {
            model = modelSettings.Model,
            messages = messages.Select(m => new
            {
                role = m.Role.Value,
                content = string.Join("\n", m.Contents.OfType<TextContent>().Select(c => c.Text)),
            }),
            temperature = 0,
            max_tokens = 400,
        };

        var request = new HttpRequestMessage(HttpMethod.Post, "/chat/completions")
        {
            Content = JsonContent.Create(payload, options: Json),
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", modelSettings.ApiKey);

        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<OpenAiResponse>(Json, cancellationToken);
        var text = body?.Choices?.FirstOrDefault()?.Message?.Content ?? string.Empty;
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, text));
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        foreach (var message in response.Messages)
        {
            yield return new ChatResponseUpdate
            {
                Role = ChatRole.Assistant,
                Contents = message.Contents,
            };
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType == typeof(IChatClient) ? this : null;

    public void Dispose() => http.Dispose();

    private sealed record OpenAiResponse(List<OpenAiChoice>? Choices);

    private sealed record OpenAiChoice(OpenAiMessage? Message);

    private sealed record OpenAiMessage(string? Content);
}

/// <summary>
/// Adapts <see cref="IChatClient"/> to the assistant's small model contract.
/// Tools are described in the system prompt and the model answers with either
/// a tool call or a short text answer, which keeps the loop testable and keeps
/// numeric values out of the model's hands.
/// </summary>
public sealed class MicrosoftAiModelClient(IChatClient client, ILogger<MicrosoftAiModelClient> logger) : IModelClient
{
    public string Name => "openai-compatible";

    public async Task<ModelTurn> CompleteAsync(ModelRequest request, CancellationToken ct)
    {
        var catalogue = string.Join("\n", request.Tools.Select(
            t => $"- {t.Name}: {t.Description} arguments {t.ParametersJson}"));

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, request.SystemPrompt + """

                Reply with strict JSON only, no prose outside it:
                {"tool":"<tool name>","arguments":{...}} to call one tool, or
                {"answer":"<short explanation>"} when the tool results already answer the question.
                Available tools:
                """ + "\n" + catalogue),
        };

        messages.AddRange(request.Messages.Select(m => new ChatMessage(
            m.Role switch
            {
                "assistant" => ChatRole.Assistant,
                "tool" => ChatRole.Tool,
                _ => ChatRole.User,
            },
            m.Content)));

        var response = await client.GetResponseAsync(messages, new ChatOptions { Temperature = 0 }, ct);
        var text = string.Join("\n", response.Messages
            .SelectMany(m => m.Contents.OfType<TextContent>())
            .Select(c => c.Text)).Trim();

        try
        {
            using var document = JsonDocument.Parse(ExtractJson(text));
            var root = document.RootElement;
            if (root.TryGetProperty("tool", out var tool) && tool.ValueKind == JsonValueKind.String)
            {
                var arguments = root.TryGetProperty("arguments", out var args) ? args.GetRawText() : "{}";
                return new ModelTurn(null, [new ModelToolCall(tool.GetString()!, arguments)]);
            }

            if (root.TryGetProperty("answer", out var answer) && answer.ValueKind == JsonValueKind.String)
            {
                return new ModelTurn(answer.GetString(), []);
            }
        }
        catch (JsonException ex)
        {
            logger.LogWarning("Model reply was not valid JSON: {Error}", ex.Message);
        }

        return new ModelTurn(null, []);
    }

    private static string ExtractJson(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : "{}";
    }
}
