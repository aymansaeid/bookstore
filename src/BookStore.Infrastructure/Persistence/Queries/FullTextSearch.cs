using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BookStore.Infrastructure.Persistence.Queries;

/// Builds the CONTAINS condition for one normalised search word.
public static class FullTextTerm
{
    /// A full-text index finds words by their BEGINNING, but Arabic glues
    /// particles to the front: «حديث» must also find «الحديث», «والحديث»,
    /// «بالحديث», «للحديث». So each form is looked up; the index makes the extra
    /// ones nearly free, and stored text needs no reindexing.
    private static readonly string[] ArabicPrefixes =
        ["", "ال", "و", "ب", "ل", "ف", "ك", "وال", "بال", "فال", "كال", "لل", "ولل", "وبال", "ول", "وب"];

    /// `word` comes from SearchNormalizer: letters and digits only, so it can't
    /// break out of the quotes.
    public static string For(string word)
    {
        if (word.Length == 0 || !word.All(char.IsLetterOrDigit))
            throw new ArgumentException("Expected one normalised word.", nameof(word));

        return IsArabic(word[0])
            ? string.Join(" OR ", ArabicPrefixes.Select(prefix => $"\"{prefix}{word}*\""))
            : $"\"{word}*\"";
    }

    private static bool IsArabic(char c) => c is >= '\u0600' and <= '\u06FF';
}

/// Whether this database has the full-text index. SQL Server LocalDB, and
/// installs without the Full-Text component, don't: search then falls back to
/// LIKE, which gives the same kind of results, slower.
public sealed class FullTextSupport(TimeProvider timeProvider, ILogger<FullTextSupport> logger)
{
    private static readonly TimeSpan RecheckAfter = TimeSpan.FromMinutes(1);

    private volatile bool _available;
    private long _nextCheckTicks;
    private int _warned;

    public async ValueTask<bool> IsAvailableAsync(BookStoreDbContext dbContext, CancellationToken ct = default)
    {
        if (_available)
            return true;

        var now = timeProvider.GetUtcNow().UtcTicks;
        var due = Interlocked.Read(ref _nextCheckTicks);
        if (now < due || Interlocked.CompareExchange(ref _nextCheckTicks, now + RecheckAfter.Ticks, due) != due)
            return false;

        // Ready only once the first fill has finished, or results would be missing
        // books. crawl_type 'U' = that fill is done and only edits are being added.
        _available = await dbContext.Database
            .SqlQueryRaw<int>(
                """
                SELECT COUNT(*) AS [Value]
                FROM sys.fulltext_indexes
                WHERE [object_id] = OBJECT_ID(N'dbo.Books') AND [is_enabled] = 1
                  AND ([has_crawl_completed] = 1 OR [crawl_type] = 'U')
                """)
            .SingleAsync(ct) > 0;

        if (_available)
            logger.LogInformation("Catalog search uses the full-text index.");
        else if (Interlocked.Exchange(ref _warned, 1) == 0)
            logger.LogWarning(
                "The full-text index on Books is missing or still filling: catalog search uses the slower LIKE. " +
                "See docs/production-setup.md.");

        return _available;
    }
}
