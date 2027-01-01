using BookStore.Application.Assistant;
using BookStore.Application.Books.MachineTranslation;
using BookStore.Domain.Assistant;
using BookStore.Domain.Books;
using BookStore.Domain.Common;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace BookStore.Domain.Tests.Assistant;

public class BookTranslationReplyTests
{
    [Fact]
    public void Parse_ReadsTheJson_EvenInsideAFence()
    {
        const string reply = """
            ```json
            {"title":"Riyad al-Salihin","subtitle":"Gardens of the Righteous","author":"al-Nawawi",
             "description":"A collection of hadith ﷺ.","editionLabel":null,"highlights":["Manners","Manners"," "]}
            ```
            """;

        var result = BookTranslationReply.Parse(reply);

        result.IsSuccess.Should().BeTrue();
        result.Value.Title.Should().Be("Riyad al-Salihin");
        result.Value.Author.Should().Be("al-Nawawi");
        result.Value.Description.Should().Contain("ﷺ");
        result.Value.EditionLabel.Should().BeNull();
        result.Value.Highlights.Should().Equal("Manners"); // blanks and duplicates dropped
    }

    [Theory]
    [InlineData("Sorry, I can't help with that.")]
    [InlineData("{\"subtitle\":\"no title\"}")]
    [InlineData("{\"title\": \"unterminated}")]
    public void Parse_FailsCleanly(string reply)
    {
        var result = BookTranslationReply.Parse(reply);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("MachineTranslation.InvalidReply");
    }

    [Fact]
    public void Fit_CutsLongDescriptionsAtASentence()
    {
        var text = string.Concat(Enumerable.Repeat("This is one sentence. ", 300)); // ~6,600 chars

        var fitted = BookTranslationReply.Fit(text, BookTranslation.MaxDescriptionLength, sentences: true)!;

        fitted.Length.Should().BeLessThanOrEqualTo(BookTranslation.MaxDescriptionLength);
        fitted.Should().EndWith("sentence.");
    }

    [Fact]
    public void Fit_NeverCutsAWordInHalf()
    {
        var fitted = BookTranslationReply.Fit("alpha beta gamma delta", 14, sentences: false);

        fitted.Should().Be("alpha beta");
    }
}

public class BookSourceTextTests
{
    private static BookSourceText Source(string description = "وصف", string? transliteration = null) =>
        new("رياض الصالحين", null, "النووي", description, null, ["الآداب"], transliteration);

    [Fact]
    public void Hash_ChangesWithTheArabic_NotWithTheTransliterationHint()
    {
        Source().Hash().Should().Be(Source().Hash());
        Source().Hash().Should().HaveLength(64);
        Source("وصف آخر").Hash().Should().NotBe(Source().Hash());
        Source(transliteration: "Riyad al-Salihin").Hash().Should().Be(Source().Hash());
    }

    [Fact]
    public void UserMessage_NamesTheLanguage_AndKeepsArabicReadable()
    {
        var message = BookTranslationPrompt.UserMessage(Source(), Language.Tr);

        message.Should().Contain("Turkish").And.Contain("رياض الصالحين"); // not \u escaped
    }
}

public class BookTranslatorTests
{
    private static Book CreateBook() =>
        Book.Create("رياض الصالحين", null, "النووي", Slug.Create("رياض الصالحين"), "",
            "كتاب جامع في الآداب.", BookFormat.Hardcover, 600, "ar", null, null,
            BookDimensions.Create(900, 40, 170, 240), Money.From(450m, "TRY"), 5);

    private sealed class FakeProvider(AiChatResponse? response = null, bool enabled = true) : IAiChatProvider
    {
        public int Calls { get; private set; }
        public bool IsEnabled => enabled;

        public Task<AiChatResponse> CompleteAsync(AiChatRequest request, CancellationToken ct = default)
        {
            Calls++;
            return response is null
                ? throw new AiProviderException("Claude API returned 529.", 529)
                : Task.FromResult(response);
        }
    }

    private sealed class FakeLedger(decimal spent = 0m) : IAiUsageLedger
    {
        public List<AiUsageEntry> Entries { get; } = [];
        public void Add(AiUsageEntry entry) => Entries.Add(entry);
        public Task<decimal> GetCostSinceAsync(string feature, DateTimeOffset fromUtc, CancellationToken ct = default) =>
            Task.FromResult(spent);
    }

    private static AiChatResponse Reply(string text, AiStopReason stop = AiStopReason.EndTurn) =>
        new(text, [], stop, new AiUsage(2000, 800, 0, 0), default);

    private static BookTranslator Translator(IAiChatProvider provider, IAiUsageLedger ledger) =>
        new(provider, ledger, Options.Create(new MachineTranslationOptions { MonthlyBudgetUsd = 3m }),
            Options.Create(new AssistantOptions()));

    [Fact]
    public async Task GoodReply_IsParsed_AndItsCostRecorded()
    {
        var ledger = new FakeLedger();
        var translator = Translator(new FakeProvider(Reply("""{"title":"Riyad al-Salihin","highlights":[]}""")), ledger);

        var attempt = await translator.TranslateAsync(CreateBook(), Language.En, CancellationToken.None);

        attempt.Text.IsSuccess.Should().BeTrue();
        attempt.SourceHash.Should().HaveLength(64);
        // 2,000 × 0.10 + 800 × 0.50 = 600 per million
        attempt.CostUsd.Should().Be(0.0006m);
        ledger.Entries.Should().ContainSingle(e => e.Feature == AiFeatures.BookTranslation && e.Succeeded && e.CostUsd == 0.0006m);
    }

    [Fact]
    public async Task Refusal_IsAFailure_ButStillPaidFor()
    {
        var ledger = new FakeLedger();
        var translator = Translator(new FakeProvider(Reply("", AiStopReason.Refusal)), ledger);

        var attempt = await translator.TranslateAsync(CreateBook(), Language.En, CancellationToken.None);

        attempt.Text.Error.Code.Should().Be("MachineTranslation.Refused");
        ledger.Entries.Should().ContainSingle(e => !e.Succeeded);
    }

    [Fact]
    public async Task SpentBudget_MeansNoCall()
    {
        var provider = new FakeProvider(Reply("{}"));
        var translator = Translator(provider, new FakeLedger(spent: 3m));

        var attempt = await translator.TranslateAsync(CreateBook(), Language.En, CancellationToken.None);

        attempt.Text.Error.Code.Should().Be("MachineTranslation.BudgetExhausted");
        MachineTranslationErrors.IsTransient(attempt.Text.Error).Should().BeTrue();
        provider.Calls.Should().Be(0);
    }

    [Fact]
    public async Task ProviderDown_IsTransient_AndCostsNothing()
    {
        var ledger = new FakeLedger();
        var translator = Translator(new FakeProvider(response: null), ledger);

        var attempt = await translator.TranslateAsync(CreateBook(), Language.Tr, CancellationToken.None);

        MachineTranslationErrors.IsTransient(attempt.Text.Error).Should().BeTrue();
        ledger.Entries.Should().BeEmpty();
    }
}
