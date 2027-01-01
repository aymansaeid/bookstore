using BookStore.Domain.Currencies;
using BookStore.Domain.Assistant;
using BookStore.Domain.Auth;
using BookStore.Domain.Books;
using BookStore.Domain.Catalog;
using BookStore.Domain.Coupons;
using BookStore.Domain.Customers;
using BookStore.Domain.Legal;
using BookStore.Domain.Library;
using BookStore.Domain.Loyalty;
using BookStore.Domain.Notifications;
using BookStore.Domain.Orders;
using BookStore.Domain.ReadingPaths;
using BookStore.Domain.Returns;
using BookStore.Domain.Reviews;
using BookStore.Domain.Shipping;
using BookStore.Domain.Users;
using BookStore.Domain.Wishlists;
using BookStore.Infrastructure.Persistence.Outbox;
using BookStore.Infrastructure.Persistence.Payments;
using BookStore.Infrastructure.Persistence.Webhooks;
using Microsoft.EntityFrameworkCore;
namespace BookStore.Infrastructure.Persistence;

public sealed class BookStoreDbContext(DbContextOptions<BookStoreDbContext> options) : DbContext(options)
{
    public DbSet<Book> Books => Set<Book>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<Coupon> Coupons => Set<Coupon>();
    public DbSet<ShippingZone> ShippingZones => Set<ShippingZone>();
    public DbSet<AdminUser> AdminUsers => Set<AdminUser>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<ProcessedPaymentEvent> ProcessedPaymentEvents => Set<ProcessedPaymentEvent>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<SecurityToken> SecurityTokens => Set<SecurityToken>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<StockNotification> StockNotifications => Set<StockNotification>();
    public DbSet<WishlistItem> WishlistItems => Set<WishlistItem>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<ReturnRequest> ReturnRequests => Set<ReturnRequest>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Muhaqqiq> Muhaqqiqs => Set<Muhaqqiq>();

    public DbSet<LibraryEntry> LibraryEntries => Set<LibraryEntry>();

    public DbSet<LegalDocument> LegalDocuments => Set<LegalDocument>();
    public DbSet<OrderLegalRecord> OrderLegalRecords => Set<OrderLegalRecord>();

    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<MuhaqqiqFollow> MuhaqqiqFollows => Set<MuhaqqiqFollow>();

    public DbSet<ReadingPath> ReadingPaths => Set<ReadingPath>();
    public DbSet<PathEnrollment> PathEnrollments => Set<PathEnrollment>();

    public DbSet<LoyaltyTransaction> LoyaltyTransactions => Set<LoyaltyTransaction>();

    public DbSet<AiConversation> AiConversations => Set<AiConversation>();
    public DbSet<AiUsageEntry> AiUsageEntries => Set<AiUsageEntry>();
    public DbSet<BookTranslationDraft> BookTranslationDrafts => Set<BookTranslationDraft>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
    public DbSet<ExchangeRatePolicy> ExchangeRatePolicies => Set<ExchangeRatePolicy>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BookStoreDbContext).Assembly);
    }
}