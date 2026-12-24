using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookStore.Application.Assistant;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BookStore.Infrastructure.Assistant;

public sealed class ClaudeChatProvider(
    HttpClient http, IOptions<AssistantOptions> options, ILogger<ClaudeChatProvider> logger) : IAiChatProvider
{
    public bool IsEnabled => true;

    public async Task<AiChatResponse> CompleteAsync(AiChatRequest request, CancellationToken ct = default)
    {
        var body = ClaudeMessagesJson.BuildRequest(request, options.Value.Claude.Model);

        using var message = new HttpRequestMessage(HttpMethod.Post, "v1/messages")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new AiProviderException("Claude API unreachable.", inner: ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new AiProviderException("Claude API timed out.", inner: ex);
        }

        using (response)
        {
            var json = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Claude API returned {Status}: {Body}",
                    (int)response.StatusCode, json.Length > 500 ? json[..500] : json);
                throw new AiProviderException($"Claude API returned {(int)response.StatusCode}.", (int)response.StatusCode);
            }

            return ClaudeMessagesJson.ParseResponse(json);
        }
    }
}

public sealed class DisabledChatProvider : IAiChatProvider
{
    public bool IsEnabled => false;

    public Task<AiChatResponse> CompleteAsync(AiChatRequest request, CancellationToken ct = default) =>
        throw new AiProviderException("The assistant is switched off (Assistant:Provider = Disabled).");
}

/// Messages API wire format. No temperature/top_p/top_k: Haiku 5.5 rejects
/// non-default values. The cache breakpoint on the shop block also covers the
/// tools, which come before the system prompt.
public static class ClaudeMessagesJson
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string BuildRequest(AiChatRequest request, string model)
    {
        var system = new JsonArray();
        foreach (var block in request.System.Where(b => !string.IsNullOrWhiteSpace(b.Text)))
        {
            var node = new JsonObject { ["type"] = "text", ["text"] = block.Text };
            if (block.Cache)
                node["cache_control"] = new JsonObject { ["type"] = "ephemeral" };
            system.Add(node);
        }

        var tools = new JsonArray();
        foreach (var tool in request.Tools)
            tools.Add(new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["input_schema"] = JsonNode.Parse(tool.InputSchema.GetRawText())
            });

        var messages = new JsonArray();
        foreach (var turn in request.Turns)
        {
            switch (turn)
            {
                case AiUserTurn user:
                    messages.Add(new JsonObject { ["role"] = "user", ["content"] = user.Text });
                    break;

                case AiAssistantTurn assistant:
                    messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = assistant.Text });
                    break;

                case AiAssistantRawTurn raw:
                    messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = JsonNode.Parse(raw.Content.GetRawText()) });
                    break;

                case AiToolResultsTurn results:
                    var content = new JsonArray();
                    foreach (var r in results.Results)
                        content.Add(new JsonObject
                        {
                            ["type"] = "tool_result",
                            ["tool_use_id"] = r.ToolCallId,
                            ["content"] = r.Content,
                            ["is_error"] = r.IsError
                        });
                    messages.Add(new JsonObject { ["role"] = "user", ["content"] = content });
                    break;
            }
        }

        var root = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = request.MaxTokens,
            ["system"] = system,
            ["messages"] = messages
        };
        if (tools.Count > 0)
            root["tools"] = tools;

        return root.ToJsonString(WriteOptions);
    }

    public static AiChatResponse ParseResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var content = root.GetProperty("content");

        var text = new StringBuilder();
        var calls = new List<AiToolCall>();

        foreach (var block in content.EnumerateArray())
        {
            switch (block.GetProperty("type").GetString())
            {
                case "text":
                    text.Append(block.GetProperty("text").GetString());
                    break;
                case "tool_use":
                    calls.Add(new AiToolCall(
                        block.GetProperty("id").GetString()!,
                        block.GetProperty("name").GetString()!,
                        block.GetProperty("input").Clone()));
                    break;
                    // thinking / redacted_thinking: kept only inside RawContent.
            }
        }

        var stop = root.TryGetProperty("stop_reason", out var s) && s.ValueKind == JsonValueKind.String
            ? s.GetString() switch
            {
                "end_turn" or "stop_sequence" => AiStopReason.EndTurn,
                "tool_use" => AiStopReason.ToolUse,
                "max_tokens" => AiStopReason.MaxTokens,
                "refusal" => AiStopReason.Refusal,
                _ => AiStopReason.Other
            }
            : AiStopReason.Other;

        var usage = root.GetProperty("usage");

        return new AiChatResponse(
            text.ToString().Trim(),
            calls,
            stop,
            new AiUsage(
                Int(usage, "input_tokens"),
                Int(usage, "output_tokens"),
                Int(usage, "cache_read_input_tokens"),
                Int(usage, "cache_creation_input_tokens")),
            content.Clone());
    }

    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
}