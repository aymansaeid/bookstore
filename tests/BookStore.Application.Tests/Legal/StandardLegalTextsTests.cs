using BookStore.Application.Common;
using BookStore.Application.Legal;
using BookStore.Domain.Legal;
using FluentAssertions;

namespace BookStore.Application.Tests.Legal;

public class StandardLegalTextsTests
{
    [Fact]
    public void CoverBothCheckoutDocuments_InEveryLanguage()
    {
        foreach (var language in LegalLanguages.Supported)
        {
            StandardLegalTexts.All.Should().ContainSingle(t =>
                t.Language == language && t.Type == LegalDocumentType.PreInformationForm);
            StandardLegalTexts.All.Should().ContainSingle(t =>
                t.Language == language && t.Type == LegalDocumentType.DistanceSalesContract);
        }
    }

    [Fact]
    public void UseOnlyKnownPlaceholders()
    {
        foreach (var text in StandardLegalTexts.All)
            LegalTemplateRenderer.UnknownPlaceholders(text.Body).Should().BeEmpty($"{text.Type} ({text.Language})");
    }

    [Fact]
    public void Render_WithTablesAndNoLeftoverPlaceholders()
    {
        foreach (var text in StandardLegalTexts.All)
        {
            var context = new LegalRenderContext(
                new SellerSettings { LegalName = "Kitap Efendi Ltd." }, text.Language, "TRY", "Europe/Istanbul", 14,
                CustomerName: "Ahmet Yılmaz",
                Lines: [new LegalLine("رياض الصالحين", 1, 335m, 335m)],
                Subtotal: 335m, Discount: 0m, Shipping: 60m, GiftWrap: 0m, Total: 395m);

            var html = LegalTemplateRenderer.RenderBody(text.Body, context);

            html.Should().Contain("<table>").And.Contain("₺").And.Contain("Kitap Efendi Ltd").And.NotContain("{{");
            // Created the same way the seeder creates it.
            LegalDocument.CreateDraft(text.Type, text.Language, StandardLegalTexts.Version, text.Title, text.Body)
                .Version.Should().Be(StandardLegalTexts.Version);
        }
    }
}
