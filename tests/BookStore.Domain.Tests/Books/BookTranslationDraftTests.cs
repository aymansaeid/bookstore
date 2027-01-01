using BookStore.Domain.Books;
using BookStore.Domain.Common;
using FluentAssertions;

namespace BookStore.Domain.Tests.Books;

public class BookTranslationDraftTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private const string Hash = "ABC123";

    private static BookTranslationInput Text(string title = "Zad al-Ma'ad") =>
        new(title, "Provisions of the Hereafter", "Ibn Qayyim al-Jawziyya", "A classic work.", null, ["Fiqh", "Seerah"]);

    [Fact]
    public void Queue_StartsPending_AndRefusesArabic()
    {
        var draft = BookTranslationDraft.Queue(7, Language.En, overwrite: false, Now);

        draft.Status.Should().Be(BookTranslationDraftStatus.Pending);
        draft.IsLive.Should().BeTrue();
        draft.Title.Should().BeNull();

        var act = () => BookTranslationDraft.Queue(7, Language.Ar, overwrite: false, Now);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void MarkReady_StoresCleanText_AndAddsCost()
    {
        var draft = BookTranslationDraft.Queue(7, Language.En, false, Now);

        draft.MarkReady(Text("  Zad al-Ma'ad  "), Hash, 0.002m, Now);

        draft.Status.Should().Be(BookTranslationDraftStatus.Ready);
        draft.Title.Should().Be("Zad al-Ma'ad");
        draft.Highlights.Should().Equal("Fiqh", "Seerah");
        draft.SourceHash.Should().Be(Hash);
        draft.CostUsd.Should().Be(0.002m);
        draft.ToInput().Title.Should().Be("Zad al-Ma'ad");
    }

    [Fact]
    public void MarkReady_RejectsTextThatWouldNotApply()
    {
        var draft = BookTranslationDraft.Queue(7, Language.En, false, Now);

        var act = () => draft.MarkReady(Text(new string('x', BookTranslation.MaxTitleLength + 1)), Hash, 0m, Now);

        act.Should().Throw<ArgumentException>();
        draft.Status.Should().Be(BookTranslationDraftStatus.Pending);
    }

    [Fact]
    public void ThreeFailures_MarkFailed_AndRequeueStartsOver()
    {
        var draft = BookTranslationDraft.Queue(7, Language.Tr, false, Now);

        draft.RecordFailure("bad JSON", 0.001m, Now);
        draft.RecordFailure("bad JSON", 0.001m, Now);
        draft.Status.Should().Be(BookTranslationDraftStatus.Pending);

        draft.RecordFailure("bad JSON", 0.001m, Now);
        draft.Status.Should().Be(BookTranslationDraftStatus.Failed);
        draft.Attempts.Should().Be(BookTranslationDraft.MaxAttempts);
        draft.CostUsd.Should().Be(0.003m);
        draft.IsLive.Should().BeTrue(); // still blocks a duplicate draft

        draft.Requeue(overwrite: true);

        draft.Status.Should().Be(BookTranslationDraftStatus.Pending);
        draft.Attempts.Should().Be(0);
        draft.LastError.Should().BeNull();
        draft.Overwrite.Should().BeTrue();
        draft.CostUsd.Should().Be(0.003m); // money spent stays on record
    }

    [Fact]
    public void AppliedAndDiscarded_AreFinal()
    {
        var applied = BookTranslationDraft.Queue(7, Language.En, false, Now);
        applied.MarkReady(Text(), Hash, 0m, Now);
        applied.MarkApplied(Now);

        applied.IsLive.Should().BeFalse();
        applied.Invoking(d => d.Discard(Now)).Should().Throw<InvalidOperationException>();
        applied.Invoking(d => d.Requeue()).Should().Throw<InvalidOperationException>();

        var discarded = BookTranslationDraft.Queue(7, Language.En, false, Now);
        discarded.Discard(Now);

        discarded.Status.Should().Be(BookTranslationDraftStatus.Discarded);
        discarded.Invoking(d => d.MarkReady(Text(), Hash, 0m, Now)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void OnlyReadyDrafts_CanBeApplied()
    {
        var draft = BookTranslationDraft.Queue(7, Language.En, false, Now);

        draft.Invoking(d => d.MarkApplied(Now)).Should().Throw<InvalidOperationException>();
        draft.Invoking(d => d.ToInput()).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void AppliedDraft_LandsOnTheBook()
    {
        var book = Book.Create("زَادُ المَعَاد", "في هدي خير العباد", "ابن قيم الجوزية", Slug.Create("زاد المعاد"), "9789953",
            "", BookFormat.Hardcover, 2400, "ar", "مؤسسة الرسالة", null,
            BookDimensions.Create(5200, 240, 170, 210), Money.From(2400m, "TRY"), 10);
        var draft = BookTranslationDraft.Queue(7, Language.En, false, Now);
        draft.MarkReady(Text(), Hash, 0m, Now);

        book.SetTranslation(draft.Language, draft.ToInput());

        book.TranslationFor(Language.En)!.Title.Should().Be("Zad al-Ma'ad");
    }
}
