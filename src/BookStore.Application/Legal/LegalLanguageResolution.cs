using BookStore.Application.Abstractions.Repositories;
using BookStore.Application.Common;
using BookStore.Domain.Common;
using BookStore.Domain.Legal;

namespace BookStore.Application.Legal;

public static class LegalLanguagePolicy
{
    /// Languages to try, in order: the buyer's own language, then English,
    /// then Arabic. Checkout is never closed because one language's texts
    /// aren't published yet; the buyer accepts the texts in force, and the
    /// order records which language they were in. Publish the Turkish texts
    /// to show Turkish buyers their own language.
    public static IReadOnlyList<Language> Candidates(Language language) =>
        new[] { language, Language.En, Languages.Default }.Distinct().ToList();
}

/// The published document a reader in `language` gets, by the policy above.
public sealed class LegalDocumentResolver(ILegalDocumentRepository repository)
{
    public async Task<LegalDocument?> ResolveAsync(LegalDocumentType type, Language language, CancellationToken ct)
    {
        foreach (var candidate in LegalLanguagePolicy.Candidates(language))
        {
            var document = await repository.GetPublishedAsync(type, candidate.Code(), ct);
            if (document is not null)
                return document;
        }

        return null;
    }
}

public static class CheckoutTerms
{
    /// The version the terms checkbox must send back: the published contract's
    /// version (in the buyer's language or its fallback), or the config value
    /// until one is published. Never fails: no language closes checkout.
    public static Result<string> RequiredVersion(
        LegalDocument? contract, LegalDocument? preInformation, Language language, string configFallback) =>
        Result.Success(contract?.Version ?? configFallback);
}
