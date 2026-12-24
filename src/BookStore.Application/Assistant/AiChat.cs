using System.Text.Json;

namespace BookStore.Application.Assistant;

public sealed record AiSystemBlock(string Text, bool Cache);

public sealed record AiToolDefinition(string Name, string Description, JsonElement InputSchema);

public abstract record AiTurn;
public sealed record AiUserTurn(string Text) : AiTurn;
public sealed record AiAssistantTurn(string Text) : AiTurn;

/// The model's own content (thinking + tool calls), replayed VERBATIM inside
/// one exchange: thinking blocks must come back exactly as they were sent.
public sealed record AiAssistantRawTurn(JsonElement Content) : AiTurn;

public sealed record AiToolResultsTurn(IReadOnlyList<AiToolResult> Results) : AiTurn;
public sealed record AiToolResult(string ToolCallId, string Content, bool IsError = false);
public sealed record AiToolCall(string Id, string Name, JsonElement Input);

public enum AiStopReason { EndTurn, ToolUse, MaxTokens, Refusal, Other }

public sealed record AiUsage(int InputTokens, int OutputTokens, int CacheReadTokens, int CacheWriteTokens)
{
    public static readonly AiUsage Zero = new(0, 0, 0, 0);

    public AiUsage Add(AiUsage other) => new(
        InputTokens + other.InputTokens, OutputTokens + other.OutputTokens,
        CacheReadTokens + other.CacheReadTokens, CacheWriteTokens + other.CacheWriteTokens);
}

public sealed record AiChatRequest(
    IReadOnlyList<AiSystemBlock> System,
    IReadOnlyList<AiToolDefinition> Tools,
    IReadOnlyList<AiTurn> Turns,
    int MaxTokens);

public sealed record AiChatResponse(
    string Text,
    IReadOnlyList<AiToolCall> ToolCalls,
    AiStopReason StopReason,
    AiUsage Usage,
    JsonElement RawContent);

public sealed class AiProviderException(string message, int? statusCode = null, Exception? inner = null)
    : Exception(message, inner)
{
    public int? StatusCode { get; } = statusCode;
}

public interface IAiChatProvider
{
    bool IsEnabled { get; }

    /// Throws AiProviderException when the provider can't answer.
    Task<AiChatResponse> CompleteAsync(AiChatRequest request, CancellationToken ct = default);
}