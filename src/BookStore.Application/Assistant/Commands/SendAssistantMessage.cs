using BookStore.Application.Abstractions;
using BookStore.Application.Abstractions.Messaging;
using BookStore.Application.Abstractions.Repositories;
using BookStore.Application.Books;
using BookStore.Application.Common;
using BookStore.Domain.Assistant;
using FluentValidation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BookStore.Application.Assistant.Commands;

public enum AssistantReplyStatus
{
    Answered = 0,
    BudgetExhausted = 1,
    DailyLimitReached = 2,
    ConversationFull = 3,
    Unavailable = 4
}

public sealed record AssistantReplyDto(
    Guid? ConversationId,
    AssistantReplyStatus Status,
    string Reply,
    IReadOnlyList<BookSummaryDto> Books,
    int RemainingMessages);

/// CustomerId and ClientIp come from the verified token and the connection.
public sealed record SendAssistantMessageCommand(
    Guid? ConversationId, string Message, string? Language, int? ContextBookId,
    int? CustomerId, string? ClientIp) : ICommand<AssistantReplyDto>;

public sealed class SendAssistantMessageCommandValidator : AbstractValidator<SendAssistantMessageCommand>
{
    public SendAssistantMessageCommandValidator()
    {
        RuleFor(x => x.Message).NotEmpty().MaximumLength(AiConversation.MaxMessageLength);
        RuleFor(x => x.Language).Must(l => l is null or "ar" or "en" or "tr")
            .WithMessage("language must be ar, en or tr.");
        RuleFor(x => x.ContextBookId).GreaterThan(0).When(x => x.ContextBookId.HasValue);
    }
}

public sealed class SendAssistantMessageCommandHandler(
    IAiChatProvider provider,
    AssistantToolbox toolbox,
    AssistantPromptBuilder prompts,
    AssistantBookCards cards,
    IAiConversationRepository conversations,
    IAssistantUsageQueries usage,
    IBookRepository bookRepository,
    IUnitOfWork unitOfWork,
    IOptions<AssistantOptions> assistantOptions,
    ILogger<SendAssistantMessageCommandHandler> logger)
    : ICommandHandler<SendAssistantMessageCommand, AssistantReplyDto>
{
    private const int MaxBookCards = 6;

    public async Task<Result<AssistantReplyDto>> Handle(SendAssistantMessageCommand command, CancellationToken ct)
    {
        var options = assistantOptions.Value;
        var askedAt = DateTimeOffset.UtcNow;

        // 1. The conversation, if continuing one.
        AiConversation? conversation = null;
        if (command.ConversationId is { } conversationId)
        {
            conversation = await conversations.GetByPublicIdAsync(conversationId, ct);
            if (conversation is null || !conversation.IsAccessibleBy(command.CustomerId))
                return Result.Failure<AssistantReplyDto>(AssistantErrors.ConversationNotFound);
        }

        var language = command.Language is null && conversation is not null
            ? conversation.Language
            : AssistantTexts.Normalize(command.Language);
        var texts = AssistantTexts.For(language);

        // 2. Cheap checks first: none of these costs a token.
        if (conversation is { IsFull: true })
            return Early(conversation, AssistantReplyStatus.ConversationFull, texts.ConversationFull);

        if (!provider.IsEnabled)
            return Early(conversation, AssistantReplyStatus.Unavailable, texts.Unavailable);

        if (await usage.GetCostSinceAsync(AssistantClock.MonthStartUtc(askedAt), ct) >= options.MonthlyBudgetUsd)
            return Early(conversation, AssistantReplyStatus.BudgetExhausted, texts.BudgetExhausted);

        var ipHash = IpHasher.Hash(command.ClientIp, options.IpHashSalt);
        var dayAgo = askedAt.AddDays(-1);
        var overDailyLimit = command.CustomerId is { } customerId
            ? await usage.CountUserMessagesByCustomerSinceAsync(customerId, dayAgo, ct) >= options.DailyMessagesPerCustomer
            : await usage.CountUserMessagesByIpSinceAsync(ipHash, dayAgo, ct) >= options.DailyMessagesPerIp;
        if (overDailyLimit)
            return Early(conversation, AssistantReplyStatus.DailyLimitReached, texts.DailyLimit);

        // 3. Prompt: cached shop block + per-request block + recent history.
        var storeBlock = await prompts.BuildStoreBlockAsync(ct);
        var requestContext = await prompts.BuildRequestBlockAsync(
            language, command.CustomerId, command.ContextBookId, askedAt, ct);

        var session = new ToolSession();
        session.SeenBookIds.UnionWith(requestContext.KnownBookIds);

        var turns = new List<AiTurn>();
        if (conversation is not null)
        {
            foreach (var message in conversation.OrderedMessages.TakeLast(options.HistoryTurns * 2))
            {
                if (message.Role == AiMessageRole.User)
                {
                    turns.Add(new AiUserTurn(message.Text));
                    continue;
                }

                // Earlier answers carry their books as markers, so a follow-up
                // ("the second one?") can point at them again.
                var shown = message.GetBookIds();
                session.SeenBookIds.UnionWith(shown);
                turns.Add(new AiAssistantTurn(shown.Count == 0
                    ? message.Text
                    : $"{message.Text}\n[books shown: {string.Join(" ", shown.Select(BookMarkers.Marker))}]"));
            }
        }

        turns.Add(new AiUserTurn(command.Message.Trim()));

        AiSystemBlock[] system = [new(storeBlock, Cache: true), new(requestContext.Text, Cache: false)];

        // 4. The tool loop.
        var total = AiUsage.Zero;
        var text = string.Empty;
        var stop = AiStopReason.Other;
        var failed = false;

        try
        {
            for (var round = 1; ; round++)
            {
                var response = await provider.CompleteAsync(
                    new AiChatRequest(system, AssistantToolbox.Definitions, turns, options.MaxOutputTokens), ct);

                total = total.Add(response.Usage);
                text = response.Text;
                stop = response.StopReason;

                if (response.StopReason != AiStopReason.ToolUse || response.ToolCalls.Count == 0)
                    break;

                if (round >= options.MaxToolRounds)
                {
                    text = string.Empty; // still searching: answer with the "be more specific" text
                    break;
                }

                turns.Add(new AiAssistantRawTurn(response.RawContent));

                var results = new List<AiToolResult>();
                foreach (var call in response.ToolCalls)
                    results.Add(await toolbox.RunAsync(call, session, ct));

                turns.Add(new AiToolResultsTurn(results));
            }
        }
        catch (AiProviderException ex)
        {
            logger.LogWarning(ex, "Assistant provider failed (status {Status}).", ex.StatusCode);
            failed = true;
        }

        // 5. Turn markers into verified titles; drop anything unverified.
        string reply;
        IReadOnlyList<int> shownBookIds = [];

        if (failed)
            reply = texts.Unavailable;
        else if (stop == AiStopReason.Refusal)
            reply = texts.Refused;
        else if (string.IsNullOrWhiteSpace(text))
            reply = texts.TooBroad;
        else
        {
            var candidateIds = BookMarkers.Extract(text).Where(session.SeenBookIds.Contains).ToList();
            var verified = candidateIds.Count == 0
                ? new Dictionary<int, string>()
                : (await bookRepository.ListByIdsAsync(candidateIds, ct))
                    .Where(b => b.IsActive)
                    .ToDictionary(b => b.Id, b => b.Title);

            reply = BookMarkers.Render(text, verified);
            shownBookIds = candidateIds.Where(verified.ContainsKey).Take(MaxBookCards).ToList();

            if (string.IsNullOrWhiteSpace(reply))
                reply = texts.TooBroad;
        }

        // 6. Persist whenever tokens were spent, so the budget sees every cent.
        if (!failed || total != AiUsage.Zero)
        {
            if (conversation is null)
            {
                conversation = AiConversation.Start(command.CustomerId, language, askedAt);
                conversations.Add(conversation);
            }
            else if (command.CustomerId is { } owner)
            {
                conversation.ClaimFor(owner);
            }

            var cost = AiCostCalculator.Cost(total, options.Pricing);
            conversation.RecordExchange(
                command.Message, ipHash, askedAt, reply, shownBookIds,
                new AiUsageRecord(total.InputTokens, total.OutputTokens, total.CacheReadTokens, total.CacheWriteTokens, cost),
                DateTimeOffset.UtcNow);

            await unitOfWork.SaveChangesAsync(ct);

            logger.LogInformation(
                "Assistant answered in {Conversation}: {Input} in / {Output} out / {CacheRead} cached, ${Cost}.",
                conversation.PublicId, total.InputTokens, total.OutputTokens, total.CacheReadTokens, cost);
        }

        return Result.Success(new AssistantReplyDto(
            conversation?.PublicId,
            failed ? AssistantReplyStatus.Unavailable : AssistantReplyStatus.Answered,
            reply,
            await cards.BuildAsync(shownBookIds, ct),
            conversation?.RemainingMessages ?? AiConversation.MaxUserMessages));
    }

    private static Result<AssistantReplyDto> Early(AiConversation? conversation, AssistantReplyStatus status, string text) =>
        Result.Success(new AssistantReplyDto(
            conversation?.PublicId, status, text, [],
            conversation?.RemainingMessages ?? AiConversation.MaxUserMessages));
}