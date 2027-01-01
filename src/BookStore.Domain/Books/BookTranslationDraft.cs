using BookStore.Domain.Common;

namespace BookStore.Domain.Books;

public enum BookTranslationDraftStatus
{
    /// Waiting for the background translator.
    Pending = 0,
    /// Machine text is ready for the admin to review.
    Ready = 1,
    /// Gave up after MaxAttempts; the admin can retry.
    Failed = 2,
    /// Copied onto the book. Final.
    Applied = 3,
    /// Thrown away by the admin. Final.
    Discarded = 4
}

/// A machine translation of one book into one language, waiting for review.
/// Nothing reaches the storefront until the admin applies it.
/// At most one live draft (Pending, Ready or Failed) per book and language.
public sealed class BookTranslationDraft : AggregateRoot<int>
{
    public const int MaxAttempts = 3;
    public const int MaxErrorLength = 500;
    public const int SourceHashLength = 64;

    public int BookId { get; private set; }
    public Language Language { get; private set; }
    public BookTranslationDraftStatus Status { get; private set; }

    /// Bulk apply may replace a translation the book already has only when this is true.
    public bool Overwrite { get; private set; }

    public string? Title { get; private set; }
    public string? Subtitle { get; private set; }
    public string? Author { get; private set; }
    public string? Description { get; private set; }
    public string? EditionLabel { get; private set; }

    private readonly List<string> _highlights = [];
    public IReadOnlyCollection<string> Highlights => _highlights.AsReadOnly();

    /// Fingerprint of the Arabic text that was translated. If the Arabic has
    /// changed since, applying without review is refused.
    public string? SourceHash { get; private set; }

    public int Attempts { get; private set; }
    public string? LastError { get; private set; }

    /// Every attempt's cost added up (failed ones too).
    public decimal CostUsd { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? TranslatedAtUtc { get; private set; }
    public DateTimeOffset? ClosedAtUtc { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public bool IsLive => Status is BookTranslationDraftStatus.Pending
        or BookTranslationDraftStatus.Ready or BookTranslationDraftStatus.Failed;

    private BookTranslationDraft() { } // EF Core

    public static BookTranslationDraft Queue(int bookId, Language language, bool overwrite, DateTimeOffset atUtc)
    {
        if (bookId <= 0)
            throw new ArgumentOutOfRangeException(nameof(bookId));
        TranslationRules.EnsureTranslatable(language);

        return new BookTranslationDraft
        {
            BookId = bookId,
            Language = language,
            Overwrite = overwrite,
            Status = BookTranslationDraftStatus.Pending,
            CreatedAtUtc = atUtc
        };
    }

    public void MarkReady(BookTranslationInput text, string sourceHash, decimal costUsd, DateTimeOffset atUtc)
    {
        EnsureStatus(BookTranslationDraftStatus.Pending, "mark ready");
        if (string.IsNullOrWhiteSpace(sourceHash) || sourceHash.Length > SourceHashLength)
            throw new ArgumentException("Source hash is required.", nameof(sourceHash));

        // Same rules as BookTranslation: a draft that applies cleanly later.
        var title = TranslationRules.Required(text.Title, BookTranslation.MaxTitleLength, "Title");
        var subtitle = TranslationRules.Optional(text.Subtitle, BookTranslation.MaxSubtitleLength, "Subtitle");
        var author = TranslationRules.Optional(text.Author, BookTranslation.MaxAuthorLength, "Author");
        var description = TranslationRules.Optional(text.Description, BookTranslation.MaxDescriptionLength, "Description");
        var editionLabel = TranslationRules.Optional(text.EditionLabel, Book.MaxEditionLabelLength, "EditionLabel");
        var highlights = TranslationRules.List(text.Highlights, Book.MaxHighlights, Book.MaxHighlightLength, "Highlights");

        Title = title;
        Subtitle = subtitle;
        Author = author;
        Description = description;
        EditionLabel = editionLabel;
        _highlights.Clear();
        _highlights.AddRange(highlights);

        SourceHash = sourceHash;
        Attempts++;
        CostUsd += Math.Max(0m, costUsd);
        LastError = null;
        TranslatedAtUtc = atUtc;
        Status = BookTranslationDraftStatus.Ready;
    }

    /// A failed try. After MaxAttempts the draft stops being picked up.
    public void RecordFailure(string error, decimal costUsd, DateTimeOffset atUtc)
    {
        EnsureStatus(BookTranslationDraftStatus.Pending, "record a failure");

        Attempts++;
        CostUsd += Math.Max(0m, costUsd);
        var message = string.IsNullOrWhiteSpace(error) ? "Unknown error." : error.Trim();
        LastError = message.Length <= MaxErrorLength ? message : message[..MaxErrorLength];

        if (Attempts >= MaxAttempts)
        {
            Status = BookTranslationDraftStatus.Failed;
            ClosedAtUtc = atUtc;
        }
    }

    /// Back to the queue: after a failure, or to translate a Ready draft again.
    public void Requeue(bool? overwrite = null)
    {
        if (Status is not (BookTranslationDraftStatus.Failed or BookTranslationDraftStatus.Ready or BookTranslationDraftStatus.Pending))
            throw new InvalidOperationException($"A {Status} translation draft can't be queued again.");

        ClearText();
        Attempts = 0;
        LastError = null;
        TranslatedAtUtc = null;
        ClosedAtUtc = null;
        if (overwrite is { } o)
            Overwrite = o;
        Status = BookTranslationDraftStatus.Pending;
    }

    /// The text to copy onto the book.
    public BookTranslationInput ToInput()
    {
        EnsureStatus(BookTranslationDraftStatus.Ready, "read");
        return new BookTranslationInput(Title!, Subtitle, Author, Description, EditionLabel, _highlights.ToList());
    }

    public void MarkApplied(DateTimeOffset atUtc)
    {
        EnsureStatus(BookTranslationDraftStatus.Ready, "apply");
        Status = BookTranslationDraftStatus.Applied;
        ClosedAtUtc = atUtc;
    }

    public void Discard(DateTimeOffset atUtc)
    {
        if (!IsLive)
            throw new InvalidOperationException($"A {Status} translation draft can't be discarded.");

        Status = BookTranslationDraftStatus.Discarded;
        ClosedAtUtc = atUtc;
    }

    private void ClearText()
    {
        Title = Subtitle = Author = Description = EditionLabel = null;
        _highlights.Clear();
        SourceHash = null;
    }

    private void EnsureStatus(BookTranslationDraftStatus expected, string action)
    {
        if (Status != expected)
            throw new InvalidOperationException($"Can't {action} a {Status} translation draft (needs {expected}).");
    }
}
