using BookStore.Application.Legal;
using BookStore.Domain.Legal;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BookStore.Infrastructure.Persistence.Seeding;

public static class LegalTextSeeder
{
    /// Adds the standard pre-information form and distance sales contract
    /// (StandardLegalTexts, version 2026-12) in Arabic, English and Turkish,
    /// so every buyer reads them in their own language. Never overwrites:
    /// - no published text in that language yet: added and published;
    /// - a text already published (e.g. a development placeholder): added as
    ///   a draft only, for the admin to review and publish from the panel;
    /// - version 2026-12 already exists in that language: skipped.
    /// Runs on every startup; does nothing once all six exist.
    public static async Task SeedStandardLegalTextsAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookStoreDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("LegalTextSeeder");

        foreach (var text in StandardLegalTexts.All)
        {
            var exists = await db.LegalDocuments.AnyAsync(
                d => d.Type == text.Type && d.Language == text.Language && d.Version == StandardLegalTexts.Version, ct);
            if (exists)
                continue;

            var hasPublished = await db.LegalDocuments.AnyAsync(
                d => d.Type == text.Type && d.Language == text.Language && d.Status == LegalDocumentStatus.Published, ct);

            var document = LegalDocument.CreateDraft(
                text.Type, text.Language, StandardLegalTexts.Version, text.Title, text.Body);
            if (!hasPublished)
                document.Publish();

            db.LegalDocuments.Add(document);
            await db.SaveChangesAsync(ct);

            if (hasPublished)
                logger.LogInformation(
                    "Added the standard {Type} ({Language}) as a draft: another version is live. Review and publish it from the admin panel.",
                    text.Type, text.Language);
            else
                logger.LogInformation("Published the standard {Type} ({Language}).", text.Type, text.Language);
        }
    }
}
