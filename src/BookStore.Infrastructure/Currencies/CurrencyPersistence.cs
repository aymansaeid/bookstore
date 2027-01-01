using BookStore.Application.Currencies;
using BookStore.Domain.Currencies;
using BookStore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BookStore.Infrastructure.Currencies;

public sealed class ExchangeRateConfiguration : IEntityTypeConfiguration<ExchangeRate>
{
    public void Configure(EntityTypeBuilder<ExchangeRate> builder)
    {
        builder.ToTable("ExchangeRates");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.BaseCurrency).HasMaxLength(3).IsRequired();
        builder.Property(r => r.QuoteCurrency).HasMaxLength(3).IsRequired();
        builder.Property(r => r.Rate).HasPrecision(18, 6);
        builder.Property(r => r.Source).HasConversion<string>().HasMaxLength(20).IsRequired();

        // One row per bulletin: refreshing every hour adds nothing until the bank publishes.
        builder.HasIndex(r => new { r.Source, r.BaseCurrency, r.QuoteCurrency, r.PublishedOn }).IsUnique();
    }
}

public sealed class ExchangeRatePolicyConfiguration : IEntityTypeConfiguration<ExchangeRatePolicy>
{
    public void Configure(EntityTypeBuilder<ExchangeRatePolicy> builder)
    {
        builder.ToTable("ExchangeRatePolicies");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.MarginPercent).HasPrecision(5, 2);
        builder.Property(p => p.ManualRate).HasPrecision(18, 4);

        builder.HasData(new
        {
            Id = ExchangeRatePolicy.SingletonId,
            MarginPercent = ExchangeRatePolicy.DefaultMarginPercent,
            UpdatedAtUtc = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)
        });
    }
}

public sealed class ExchangeRateRepository(BookStoreDbContext dbContext) : IExchangeRateRepository
{
    public async Task<ExchangeRatePolicy> GetPolicyAsync(CancellationToken ct = default)
    {
        var policy = await dbContext.ExchangeRatePolicies
            .FirstOrDefaultAsync(p => p.Id == ExchangeRatePolicy.SingletonId, ct);
        if (policy is not null)
            return policy;

        // Seeded by the migration; this only covers a wiped table.
        policy = ExchangeRatePolicy.CreateDefault(DateTimeOffset.UtcNow);
        dbContext.ExchangeRatePolicies.Add(policy);
        return policy;
    }

    public Task<ExchangeRate?> GetLatestAsync(CancellationToken ct = default) =>
        dbContext.ExchangeRates.AsNoTracking()
            .Where(r => r.BaseCurrency == CurrencyCodes.Usd && r.QuoteCurrency == CurrencyCodes.Try)
            .OrderByDescending(r => r.PublishedOn).ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync(ct);

    public Task<bool> ExistsAsync(ExchangeRateSource source, DateOnly publishedOn, CancellationToken ct = default) =>
        dbContext.ExchangeRates.AnyAsync(r =>
            r.Source == source && r.BaseCurrency == CurrencyCodes.Usd && r.QuoteCurrency == CurrencyCodes.Try
            && r.PublishedOn == publishedOn, ct);

    public async Task<IReadOnlyList<ExchangeRate>> ListRecentAsync(int take, CancellationToken ct = default) =>
        await dbContext.ExchangeRates.AsNoTracking()
            .Where(r => r.BaseCurrency == CurrencyCodes.Usd && r.QuoteCurrency == CurrencyCodes.Try)
            .OrderByDescending(r => r.PublishedOn).ThenByDescending(r => r.Id)
            .Take(take)
            .ToListAsync(ct);

    public void Add(ExchangeRate rate) => dbContext.ExchangeRates.Add(rate);
}
