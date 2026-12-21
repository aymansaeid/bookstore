using System.Data.Common;
using System.Runtime.CompilerServices;
using BookStore.Domain.Books;
using BookStore.Domain.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

namespace BookStore.Infrastructure.Caching;

/// Empties the catalog cache when a book, category or muhaqqiq is edited, so an
/// admin sees a new price or title on the site immediately. Works at the
/// database layer, so no command handler has to remember to do it.
public sealed class CatalogCacheInvalidator(CatalogCache cache) : SaveChangesInterceptor, IDbTransactionInterceptor
{
    /// Changes that happen all day on their own. They must not empty the cache
    /// on every order; the short cache lifetime covers them.
    private static readonly HashSet<string> OperationalBookColumns =
    [
        nameof(Book.StockQuantity), nameof(Book.ReservedQuantity),
        nameof(Book.LowStockAlertedAtUtc), nameof(Book.LowStockThreshold), nameof(Book.RowVersion)
    ];

    private static readonly object Marker = new();

    private readonly ConditionalWeakTable<DbContext, object> _saving = new();
    private readonly ConditionalWeakTable<DbContext, object> _awaitingCommit = new();

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Inspect(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    {
        Inspect(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Saved(eventData.Context);
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken ct = default)
    {
        Saved(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => Forget(eventData.Context);

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken ct = default)
    {
        Forget(eventData.Context);
        return Task.CompletedTask;
    }

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) =>
        Committed(eventData.Context);

    public Task TransactionCommittedAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken ct = default)
    {
        Committed(eventData.Context);
        return Task.CompletedTask;
    }

    private void Inspect(DbContext? context)
    {
        if (context is not null && context.ChangeTracker.Entries().Any(ChangesTheCatalog))
            _saving.AddOrUpdate(context, Marker);
    }

    private void Saved(DbContext? context)
    {
        if (context is null || !_saving.Remove(context))
            return;

        // Inside an open transaction other requests still read the old data and
        // would cache it again, so clear only once it's committed.
        if (context.Database.CurrentTransaction is not null)
            _awaitingCommit.AddOrUpdate(context, Marker);
        else
            cache.Clear();
    }

    private void Committed(DbContext? context)
    {
        if (context is not null && _awaitingCommit.Remove(context))
            cache.Clear();
    }

    private void Forget(DbContext? context)
    {
        if (context is not null)
            _saving.Remove(context);
    }

    private static bool ChangesTheCatalog(EntityEntry entry)
    {
        if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            return false;

        // Prices, images and translations are owned entries: judge them by owner.
        IReadOnlyEntityType type = entry.Metadata;
        while (type.FindOwnership() is { } ownership)
            type = ownership.PrincipalEntityType;

        if (type.ClrType == typeof(Category) || type.ClrType == typeof(Muhaqqiq))
            return true;

        if (type.ClrType != typeof(Book))
            return false;

        return entry.Entity is not Book
               || entry.State != EntityState.Modified
               || entry.Properties.Any(p => p.IsModified && !OperationalBookColumns.Contains(p.Metadata.Name));
    }
}
