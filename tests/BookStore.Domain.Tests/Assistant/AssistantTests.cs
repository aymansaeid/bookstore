using System.Text.Json;
using BookStore.Application.Assistant;
using BookStore.Domain.Assistant;
using FluentAssertions;

namespace BookStore.Domain.Tests.Assistant;

public class BookMarkerTests
{
    [Fact]
    public void Extract_ReturnsIdsInOrder_WithoutDuplicates()
    {
        BookMarkers.Extract("ابدأ بـ [[book:12]] ثم [[book:7]] ثم [[book:12]].")
            .Should().Equal(12, 7);
    }

    [Fact]
    public void Render_UsesTheDatabaseTitle_AndDropsUnverifiedMarkers()
    {
        var text = "ابدأ بـ [[book:12]] ثم [[book:999]] وبعده [[book:7]].";
        var verified = new Dictionary<int, string> { [12] = "جامع العلوم والحكم", [7] = "فتح الباري" };

        var rendered = BookMarkers.Render(text, verified);

        rendered.Should().Be("ابدأ بـ «جامع العلوم والحكم» ثم وبعده «فتح الباري».");
        rendered.Should().NotContain("[[").And.NotContain("999");
    }
}

public class AiCostCalculatorTests
{
    private static readonly AiPricing Haiku = new();

    [Fact]
    public void NormalPrompt_UsesListPrices()
    {
        // 4,000 in × 0.10 + 600 out × 0.50 + 20,000 cached × 0.01 = 900 per million
        AiCostCalculator.Cost(new AiUsage(4000, 600, 20000, 0), Haiku).Should().Be(0.0009m);
    }

    [Fact]
    public void PromptOver100k_IsBilledAtTheHigherTier()
    {
        // (120,000 × 0.10 + 1,000 × 0.50) × 5 = 62,500 per million
        AiCostCalculator.Cost(new AiUsage(120_000, 1000, 0, 0), Haiku).Should().Be(0.0625m);
    }
}

public class AiConversationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Exchange_IsStoredAsAPair_WithTheCostOnTheAnswer()
    {
        var c = AiConversation.Start(null, "ar", Now);

        c.RecordExchange("كتاب للمبتدئ؟", "hash", Now, "أنصحك بـ «الأربعون النووية»", [3],
            new AiUsageRecord(100, 50, 0, 0, 0.0001m), Now.AddSeconds(3));

        c.OrderedMessages.Select(m => m.Role).Should().Equal(AiMessageRole.User, AiMessageRole.Assistant);
        c.OrderedMessages[1].GetBookIds().Should().Equal(3);
        c.OrderedMessages[1].CostUsd.Should().Be(0.0001m);
        c.RemainingMessages.Should().Be(AiConversation.MaxUserMessages - 1);
    }

    [Fact]
    public void ConversationStopsAtItsLimit()
    {
        var c = AiConversation.Start(null, "ar", Now);
        for (var i = 0; i < AiConversation.MaxUserMessages; i++)
            c.RecordExchange($"q{i}", "hash", Now, "a", [], AiUsageRecord.None, Now);

        c.IsFull.Should().BeTrue();
        var act = () => c.RecordExchange("one more", "hash", Now, "a", [], AiUsageRecord.None, Now);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void GuestConversation_BecomesPrivate_OnceClaimed()
    {
        var c = AiConversation.Start(null, "ar", Now);
        c.IsAccessibleBy(null).Should().BeTrue();

        c.ClaimFor(5);

        c.IsAccessibleBy(5).Should().BeTrue();
        c.IsAccessibleBy(6).Should().BeFalse();
        c.IsAccessibleBy(null).Should().BeFalse();
    }
}

public class AssistantToolboxTests
{
    [Fact]
    public void EveryToolHasAnObjectSchema_AndAUniqueName()
    {
        AssistantToolbox.Definitions.Select(d => d.Name).Should().OnlyHaveUniqueItems();
        AssistantToolbox.Definitions.Should().OnlyContain(d =>
            d.InputSchema.GetProperty("type").GetString() == "object");
    }
}