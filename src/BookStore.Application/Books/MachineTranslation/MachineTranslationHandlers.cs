using BookStore.Application.Abstractions;
using BookStore.Application.Abstractions.Auditing;
using BookStore.Application.Abstractions.Messaging;
using BookStore.Application.Abstractions.Repositories;
using BookStore.Application.Assistant;
using BookStore.Application.Books.Translations;
using BookStore.Application.Common;
using BookStore.Application.Translations;
using BookStore.Domain.Assistant;
using BookStore.Domain.Books;
using BookStore.Domain.Common;
using FluentValidation;
using Microsoft.Extensions.Options;

namespace BookStore.Application.Books.MachineTranslation;

// ============ Suggest (one book, one language, right now) ============

public sealed record BookTranslationSuggestionDto(
    int BookId, string Language, string Title, string? Subtitle, string? Author, string? Description,
    string? EditionLabel, IReadOnlyList<string> Highlights, decimal CostUsd);

/// Fills the translation form. Saves nothing on the book: the admin reviews
/// and saves with PUT /api/admin/books/{id}/translations/{lang}.
public sealed record SuggestBookTranslationCommand(int BookId, string Language) : ICommand<BookTranslationSuggestionDto>;

public sealed class SuggestBookTranslationCommandValidator : AbstractValidator<SuggestBookTranslationCommand>
{
    public SuggestBookTranslationCommandValidator()
    {
        RuleFor(x => x.BookId).GreaterThan(0);
        RuleFor(x => x.Language).NotEmpty().MaximumLength(10);
    }
}

public sealed class SuggestBookTranslationCommandHandler(
    IBookRepository bookRepository, BookTranslator translator, IUnitOfWork unitOfWork)
    : ICommandHandler<SuggestBookTranslationCommand, BookTranslationSuggestionDto>
{
    public async Task<Result<BookTranslationSuggestionDto>> Handle(SuggestBookTranslationCommand c, CancellationToken ct)
    {
        var language = TranslationLanguage.Parse(c.Language);
        if (language.IsFailure)
            return Result.Failure<BookTranslationSuggestionDto>(language.Error);

        var book = await bookRepository.GetByIdAsync(c.BookId, ct);
        if (book is null)
            return Result.Failure<BookTranslationSuggestionDto>(BookErrors.NotFound(c.BookId));

        var attempt = await translator.TranslateAsync(book, language.Value, ct);

        // The usage row is written even when the reply was unusable: it was paid for.
        await unitOfWork.SaveChangesAsync(ct);

        if (attempt.Text.IsFailure)
            return Result.Failure<BookTranslationSuggestionDto>(attempt.Text.Error);

        var t = attempt.Text.Value;
        return Result.Success(new BookTranslationSuggestionDto(
            book.Id, language.Value.Code(), t.Title, t.Subtitle, t.Author, t.Description, t.EditionLabel,
            t.Highlights ?? [], attempt.CostUsd));
    }
}

// ============ Queue (many books, in the background) ============

public sealed record QueueBookTranslationsResultDto(
    int Queued, int Requeued, int AlreadyQueued, int AlreadyTranslated, int UnknownBooks);

/// BookIds null → every active book. Languages null/empty → en and tr.
/// Overwrite false → books that already have that language are skipped.
public sealed record QueueBookTranslationsCommand(
    IReadOnlyList<int>? BookIds, IReadOnlyList<string>? Languages, bool Overwrite)
    : ICommand<QueueBookTranslationsResultDto>, IAuditableCommand
{
    public const int MaxBookIds = 1000;

    public string AuditEntityType => "BookTranslationDraft";
    public string? AuditEntityId => null;
    object IAuditableCommand.AuditDetails => new { Books = BookIds?.Count, Languages, Overwrite };
}

public sealed class QueueBookTranslationsCommandValidator : AbstractValidator<QueueBookTranslationsCommand>
{
    public QueueBookTranslationsCommandValidator()
    {
        RuleFor(x => x.BookIds!.Count).LessThanOrEqualTo(QueueBookTranslationsCommand.MaxBookIds)
            .When(x => x.BookIds is not null);
        RuleForEach(x => x.BookIds).GreaterThan(0);
        RuleFor(x => x.Languages!.Count).LessThanOrEqualTo(2).When(x => x.Languages is not null);
    }
}

public sealed class QueueBookTranslationsCommandHandler(
    IBookTranslationDraftQueries queries,
    IBookTranslationDraftRepository drafts,
    IUnitOfWork unitOfWork,
    IOptions<MachineTranslationOptions> options)
    : ICommandHandler<QueueBookTranslationsCommand, QueueBookTranslationsResultDto>
{
    public async Task<Result<QueueBookTranslationsResultDto>> Handle(QueueBookTranslationsCommand c, CancellationToken ct)
    {
        if (!options.Value.Enabled)
            return Result.Failure<QueueBookTranslationsResultDto>(MachineTranslationErrors.Disabled);

        var languages = new List<Language>();
        foreach (var code in c.Languages is { Count: > 0 } ? c.Languages : Languages.Translatable.Codes())
        {
            var parsed = TranslationLanguage.Parse(code);
            if (parsed.IsFailure)
                return Result.Failure<QueueBookTranslationsResultDto>(parsed.Error);
            if (!languages.Contains(parsed.Value))
                languages.Add(parsed.Value);
        }

        var requestedIds = c.BookIds?.Distinct().ToList();

        // Named books are queued even when hidden from the shop; "all" means active books.
        var books = await queries.ListBookLanguagesAsync(requestedIds, activeOnly: requestedIds is null, ct);
        var unknown = requestedIds is null ? 0 : requestedIds.Except(books.Select(b => b.BookId)).Count();

        var live = (await drafts.ListLiveAsync(requestedIds, ct))
            .ToDictionary(d => (d.BookId, d.Language));

        int queued = 0, requeued = 0, alreadyQueued = 0, alreadyTranslated = 0;
        var now = DateTimeOffset.UtcNow;

        foreach (var book in books)
        {
            foreach (var language in languages)
            {
                if (book.Translated.Contains(language) && !c.Overwrite)
                {
                    alreadyTranslated++;
                    continue;
                }

                if (live.TryGetValue((book.BookId, language), out var draft))
                {
                    if (draft.Status == BookTranslationDraftStatus.Failed)
                    {
                        draft.Requeue(c.Overwrite);
                        requeued++;
                    }
                    else
                    {
                        alreadyQueued++;
                    }
                    continue;
                }

                drafts.Add(BookTranslationDraft.Queue(book.BookId, language, c.Overwrite, now));
                queued++;
            }
        }

        if (queued + requeued > 0)
            await unitOfWork.SaveChangesAsync(ct);

        return Result.Success(new QueueBookTranslationsResultDto(queued, requeued, alreadyQueued, alreadyTranslated, unknown));
    }
}

// ============ Background: translate the next draft ============

public enum BookTranslationWorkResult
{
    /// Queue empty.
    Idle = 0,
    Translated = 1,
    /// Claude answered but the reply was unusable; an attempt was used.
    Failed = 2,
    /// Switched off, budget spent or Claude unreachable: try again later.
    Unavailable = 3,
    /// The book is gone or the draft changed meanwhile; nothing to do.
    Skipped = 4
}

/// Sent by the background worker only.
public sealed record ProcessNextBookTranslationCommand : ICommand<BookTranslationWorkResult>;

public sealed class ProcessNextBookTranslationCommandHandler(
    IBookTranslationDraftRepository drafts,
    IBookRepository bookRepository,
    BookTranslator translator,
    IUnitOfWork unitOfWork)
    : ICommandHandler<ProcessNextBookTranslationCommand, BookTranslationWorkResult>
{
    public async Task<Result<BookTranslationWorkResult>> Handle(ProcessNextBookTranslationCommand c, CancellationToken ct)
    {
        // Cheap check before touching the queue.
        if (await translator.CheckAvailableAsync(ct) is not null)
            return Result.Success(BookTranslationWorkResult.Unavailable);

        var draft = await drafts.GetNextPendingAsync(ct);
        if (draft is null)
            return Result.Success(BookTranslationWorkResult.Idle);

        var now = DateTimeOffset.UtcNow;
        var book = await bookRepository.GetByIdAsync(draft.BookId, ct);
        if (book is null)
        {
            draft.Discard(now);
            return await SaveAsync(BookTranslationWorkResult.Skipped, ct);
        }

        var attempt = await translator.TranslateAsync(book, draft.Language, ct);

        if (attempt.Text.IsFailure && MachineTranslationErrors.IsTransient(attempt.Text.Error))
            return Result.Success(BookTranslationWorkResult.Unavailable); // nothing billed, draft untouched

        if (attempt.Text.IsFailure)
        {
            draft.RecordFailure(attempt.Text.Error.Message, attempt.CostUsd, now);
            return await SaveAsync(BookTranslationWorkResult.Failed, ct);
        }

        try
        {
            draft.MarkReady(attempt.Text.Value, attempt.SourceHash, attempt.CostUsd, now);
        }
        catch (ArgumentException ex)
        {
            draft.RecordFailure(ex.Message, attempt.CostUsd, now);
            return await SaveAsync(BookTranslationWorkResult.Failed, ct);
        }

        return await SaveAsync(BookTranslationWorkResult.Translated, ct);
    }

    private async Task<Result<BookTranslationWorkResult>> SaveAsync(BookTranslationWorkResult result, CancellationToken ct)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(ct);
            return Result.Success(result);
        }
        catch (ConcurrencyConflictException)
        {
            // The admin discarded or requeued the draft while Claude was working.
            return Result.Success(BookTranslationWorkResult.Skipped);
        }
    }
}

// ============ Apply one draft ============

/// The admin's corrected text. When sent, it is applied instead of the
/// machine text, even if the Arabic changed (the admin has read both).
public sealed record BookTranslationEdit(
    string Title, string? Subtitle, string? Author, string? Description, string? EditionLabel,
    IReadOnlyList<string>? Highlights);

public sealed record ApplyBookTranslationDraftCommand(int DraftId, BookTranslationEdit? Edit)
    : ICommand<BookTranslationDto>, IAuditableCommand
{
    public string AuditEntityType => "BookTranslationDraft";
    public string? AuditEntityId => DraftId.ToString();
    object IAuditableCommand.AuditDetails => new { DraftId, Edited = Edit is not null, Edit?.Title };
}

public sealed class ApplyBookTranslationDraftCommandValidator : AbstractValidator<ApplyBookTranslationDraftCommand>
{
    public ApplyBookTranslationDraftCommandValidator()
    {
        RuleFor(x => x.DraftId).GreaterThan(0);
        When(x => x.Edit is not null, () =>
        {
            RuleFor(x => x.Edit!.Title).NotEmpty().MaximumLength(BookTranslation.MaxTitleLength);
            RuleFor(x => x.Edit!.Subtitle).MaximumLength(BookTranslation.MaxSubtitleLength);
            RuleFor(x => x.Edit!.Author).MaximumLength(BookTranslation.MaxAuthorLength);
            RuleFor(x => x.Edit!.Description).MaximumLength(BookTranslation.MaxDescriptionLength);
            RuleFor(x => x.Edit!.EditionLabel).MaximumLength(Book.MaxEditionLabelLength);
            RuleFor(x => x.Edit!.Highlights!.Count).LessThanOrEqualTo(Book.MaxHighlights)
                .When(x => x.Edit!.Highlights is not null);
            RuleForEach(x => x.Edit!.Highlights).MaximumLength(Book.MaxHighlightLength);
        });
    }
}

public sealed class ApplyBookTranslationDraftCommandHandler(
    IBookTranslationDraftRepository drafts, IBookRepository bookRepository, IUnitOfWork unitOfWork)
    : ICommandHandler<ApplyBookTranslationDraftCommand, BookTranslationDto>
{
    public async Task<Result<BookTranslationDto>> Handle(ApplyBookTranslationDraftCommand c, CancellationToken ct)
    {
        var draft = await drafts.GetByIdAsync(c.DraftId, ct);
        if (draft is null)
            return Result.Failure<BookTranslationDto>(MachineTranslationErrors.DraftNotFound(c.DraftId));
        if (draft.Status != BookTranslationDraftStatus.Ready)
            return Result.Failure<BookTranslationDto>(MachineTranslationErrors.DraftNotReady(draft.Id, draft.Status));

        var book = await bookRepository.GetByIdAsync(draft.BookId, ct);
        if (book is null)
            return Result.Failure<BookTranslationDto>(BookErrors.NotFound(draft.BookId));

        BookTranslationInput input;
        if (c.Edit is { } e)
        {
            input = new BookTranslationInput(e.Title, e.Subtitle, e.Author, e.Description, e.EditionLabel, e.Highlights);
        }
        else
        {
            if (BookSourceText.From(book).Hash() != draft.SourceHash)
                return Result.Failure<BookTranslationDto>(MachineTranslationErrors.SourceChanged(draft.Id));
            input = draft.ToInput();
        }

        try
        {
            book.SetTranslation(draft.Language, input);
        }
        catch (ArgumentException ex)
        {
            return Result.Failure<BookTranslationDto>(TranslationErrors.Invalid(ex.Message));
        }

        draft.MarkApplied(DateTimeOffset.UtcNow);
        await unitOfWork.SaveChangesAsync(ct);

        return Result.Success(book.TranslationFor(draft.Language)!.ToDto());
    }
}

// ============ Apply every ready draft ============

public sealed record ApplyReadyBookTranslationsResultDto(
    int Applied, int SkippedSourceChanged, int SkippedInvalid, int BooksMissing, int ReadyLeft);

/// Copies Ready drafts onto their books in one save. Only drafts whose book
/// lacks that language, or that were queued with Overwrite, are taken.
public sealed record ApplyReadyBookTranslationsCommand(int? Max)
    : ICommand<ApplyReadyBookTranslationsResultDto>, IAuditableCommand
{
    public string AuditEntityType => "BookTranslationDraft";
    public string? AuditEntityId => null;
}

public sealed class ApplyReadyBookTranslationsCommandValidator : AbstractValidator<ApplyReadyBookTranslationsCommand>
{
    public ApplyReadyBookTranslationsCommandValidator()
    {
        RuleFor(x => x.Max).InclusiveBetween(1, 1000).When(x => x.Max.HasValue);
    }
}

public sealed class ApplyReadyBookTranslationsCommandHandler(
    IBookTranslationDraftRepository drafts,
    IBookTranslationDraftQueries queries,
    IBookRepository bookRepository,
    IUnitOfWork unitOfWork,
    IOptions<MachineTranslationOptions> options)
    : ICommandHandler<ApplyReadyBookTranslationsCommand, ApplyReadyBookTranslationsResultDto>
{
    public async Task<Result<ApplyReadyBookTranslationsResultDto>> Handle(ApplyReadyBookTranslationsCommand c, CancellationToken ct)
    {
        var max = Math.Min(c.Max ?? options.Value.BulkApplyMax, options.Value.BulkApplyMax);
        var ready = await drafts.ListReadyAsync(max, ct);

        var books = (await bookRepository.ListForUpdateAsync(ready.Select(d => d.BookId).Distinct().ToList(), ct))
            .ToDictionary(b => b.Id);
        var hashes = new Dictionary<int, string>();

        int applied = 0, sourceChanged = 0, invalid = 0, missing = 0;
        var now = DateTimeOffset.UtcNow;

        foreach (var draft in ready)
        {
            if (!books.TryGetValue(draft.BookId, out var book))
            {
                draft.Discard(now);
                missing++;
                continue;
            }

            if (!hashes.TryGetValue(book.Id, out var hash))
                hashes[book.Id] = hash = BookSourceText.From(book).Hash();

            if (hash != draft.SourceHash)
            {
                sourceChanged++; // left Ready: the admin retries or edits it
                continue;
            }

            try
            {
                book.SetTranslation(draft.Language, draft.ToInput());
            }
            catch (ArgumentException)
            {
                invalid++;
                continue;
            }

            draft.MarkApplied(now);
            applied++;
        }

        if (applied + missing > 0)
            await unitOfWork.SaveChangesAsync(ct);

        var counts = await queries.CountAsync(AssistantClock.MonthStartUtc(now), ct);
        return Result.Success(new ApplyReadyBookTranslationsResultDto(applied, sourceChanged, invalid, missing, counts.Ready));
    }
}

// ============ Discard / retry ============

public sealed record DiscardBookTranslationDraftCommand(int DraftId) : ICommand, IAuditableCommand
{
    public string AuditEntityType => "BookTranslationDraft";
    public string? AuditEntityId => DraftId.ToString();
}

public sealed class DiscardBookTranslationDraftCommandHandler(IBookTranslationDraftRepository drafts, IUnitOfWork unitOfWork)
    : ICommandHandler<DiscardBookTranslationDraftCommand>
{
    public async Task<Result> Handle(DiscardBookTranslationDraftCommand c, CancellationToken ct)
    {
        var draft = await drafts.GetByIdAsync(c.DraftId, ct);
        if (draft is null)
            return Result.Failure(MachineTranslationErrors.DraftNotFound(c.DraftId));
        if (draft.Status == BookTranslationDraftStatus.Discarded)
            return Result.Success(); // idempotent
        if (!draft.IsLive)
            return Result.Failure(MachineTranslationErrors.DraftClosed(draft.Id, draft.Status));

        draft.Discard(DateTimeOffset.UtcNow);
        await unitOfWork.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// Failed → back in the queue. Ready → translated again (e.g. the Arabic changed).
public sealed record RetryBookTranslationDraftCommand(int DraftId) : ICommand, IAuditableCommand
{
    public string AuditEntityType => "BookTranslationDraft";
    public string? AuditEntityId => DraftId.ToString();
}

public sealed class RetryBookTranslationDraftCommandHandler(
    IBookTranslationDraftRepository drafts, IUnitOfWork unitOfWork, IOptions<MachineTranslationOptions> options)
    : ICommandHandler<RetryBookTranslationDraftCommand>
{
    public async Task<Result> Handle(RetryBookTranslationDraftCommand c, CancellationToken ct)
    {
        if (!options.Value.Enabled)
            return Result.Failure(MachineTranslationErrors.Disabled);

        var draft = await drafts.GetByIdAsync(c.DraftId, ct);
        if (draft is null)
            return Result.Failure(MachineTranslationErrors.DraftNotFound(c.DraftId));
        if (!draft.IsLive)
            return Result.Failure(MachineTranslationErrors.DraftClosed(draft.Id, draft.Status));

        draft.Requeue();
        await unitOfWork.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ============ Queries ============

public sealed record GetBookTranslationDraftsQuery(
    string? Status, string? Language, int? BookId, int Page = 1, int PageSize = 20)
    : IQuery<PagedResult<BookTranslationDraftDto>>;

public sealed class GetBookTranslationDraftsQueryValidator : AbstractValidator<GetBookTranslationDraftsQuery>
{
    public GetBookTranslationDraftsQueryValidator()
    {
        RuleFor(x => x.Status)
            .Must(s => s is null || Enum.TryParse<BookTranslationDraftStatus>(s, ignoreCase: true, out _))
            .WithMessage("status must be Pending, Ready, Failed, Applied or Discarded.");
        RuleFor(x => x.BookId).GreaterThan(0).When(x => x.BookId.HasValue);
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class GetBookTranslationDraftsQueryHandler(IBookTranslationDraftQueries queries)
    : IQueryHandler<GetBookTranslationDraftsQuery, PagedResult<BookTranslationDraftDto>>
{
    public async Task<Result<PagedResult<BookTranslationDraftDto>>> Handle(GetBookTranslationDraftsQuery q, CancellationToken ct)
    {
        Language? language = null;
        if (!string.IsNullOrWhiteSpace(q.Language))
        {
            var parsed = TranslationLanguage.Parse(q.Language);
            if (parsed.IsFailure)
                return Result.Failure<PagedResult<BookTranslationDraftDto>>(parsed.Error);
            language = parsed.Value;
        }

        BookTranslationDraftStatus? status = q.Status is null
            ? null
            : Enum.Parse<BookTranslationDraftStatus>(q.Status, ignoreCase: true);

        return Result.Success(await queries.ListAsync(status, language, q.BookId, q.Page, q.PageSize, ct));
    }
}

public sealed record MachineTranslationSummaryDto(
    bool Enabled, bool WorkerEnabled,
    decimal MonthlyBudgetUsd, decimal SpentThisMonthUsd, bool BudgetExhausted,
    int Pending, int Ready, int Failed, int AppliedThisMonth,
    int Books, int MissingEn, int MissingTr);

public sealed record GetMachineTranslationSummaryQuery : IQuery<MachineTranslationSummaryDto>;

public sealed class GetMachineTranslationSummaryQueryHandler(
    IBookTranslationDraftQueries queries,
    IAiUsageLedger ledger,
    IAiChatProvider provider,
    IOptions<MachineTranslationOptions> options)
    : IQueryHandler<GetMachineTranslationSummaryQuery, MachineTranslationSummaryDto>
{
    public async Task<Result<MachineTranslationSummaryDto>> Handle(GetMachineTranslationSummaryQuery q, CancellationToken ct)
    {
        var o = options.Value;
        var monthStart = AssistantClock.MonthStartUtc(DateTimeOffset.UtcNow);

        var spent = await ledger.GetCostSinceAsync(AiFeatures.BookTranslation, monthStart, ct);
        var counts = await queries.CountAsync(monthStart, ct);
        var coverage = await queries.GetCoverageAsync(activeOnly: true, ct);

        return Result.Success(new MachineTranslationSummaryDto(
            o.Enabled && provider.IsEnabled, o.WorkerEnabled,
            o.MonthlyBudgetUsd, spent, spent >= o.MonthlyBudgetUsd,
            counts.Pending, counts.Ready, counts.Failed, counts.AppliedThisMonth,
            coverage.Books, coverage.MissingEn, coverage.MissingTr));
    }
}
