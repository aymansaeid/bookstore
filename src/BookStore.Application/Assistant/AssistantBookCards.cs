using BookStore.Application.Abstractions.Repositories;
using BookStore.Application.Abstractions.Reviews.Queries;
using BookStore.Application.Abstractions.Storage;
using BookStore.Application.Books;
using BookStore.Application.Currencies;

namespace BookStore.Application.Assistant;

/// Cards under an answer: always the live title, price, stock and cover from
/// the database, never anything the model wrote.
public sealed class AssistantBookCards(
    IBookRepository bookRepository, IReviewQueries reviewQueries, IFileStorage fileStorage, IPriceViews priceViews)
{
    public async Task<IReadOnlyList<BookSummaryDto>> BuildAsync(IReadOnlyList<int> bookIds, CancellationToken ct)
    {
        if (bookIds.Count == 0)
            return [];

        var books = (await bookRepository.ListByIdsAsync(bookIds.Distinct().ToList(), ct))
            .Where(b => b.IsActive)
            .ToDictionary(b => b.Id);
        var ratings = await reviewQueries.GetRatingSnapshotsAsync(books.Keys.ToList(), ct);
        var prices = await priceViews.ForRequestAsync(ct);

        return bookIds
            .Where(books.ContainsKey)
            .Distinct()
            .Select(id => books[id].ToSummaryDto(fileStorage, prices, ratings.GetValueOrDefault(id)))
            .ToList();
    }
}