using BookStore.Application.Abstractions;
using BookStore.Application.Abstractions.Auditing;
using BookStore.Application.Abstractions.Messaging;
using BookStore.Application.Common;
using BookStore.Domain.Currencies;
using FluentValidation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BookStore.Application.Currencies;

// ============ Refresh from the central bank (worker, or the admin's button) ============

public enum ExchangeRateRefreshOutcome
{
    /// A new bulletin was stored.
    Updated = 0,
    /// The bank hasn't published anything newer.
    Unchanged = 1
}

public sealed record ExchangeRateRefreshResultDto(ExchangeRateRefreshOutcome Outcome, decimal TryPerUsd, DateOnly PublishedOn);

public sealed record RefreshExchangeRateCommand : ICommand<ExchangeRateRefreshResultDto>;

public sealed class RefreshExchangeRateCommandHandler(
    IExchangeRateSource source,
    IExchangeRateRepository repository,
    IExchangeRates rates,
    IUnitOfWork unitOfWork,
    IOptions<CurrencyOptions> options,
    ILogger<RefreshExchangeRateCommandHandler> logger)
    : ICommandHandler<RefreshExchangeRateCommand, ExchangeRateRefreshResultDto>
{
    public async Task<Result<ExchangeRateRefreshResultDto>> Handle(RefreshExchangeRateCommand c, CancellationToken ct)
    {
        FetchedRate fetched;
        try
        {
            fetched = await source.FetchUsdTryAsync(ct);
        }
        catch (ExchangeRateSourceException ex)
        {
            logger.LogWarning(ex, "Central bank rate could not be read.");
            return Result.Failure<ExchangeRateRefreshResultDto>(CurrencyErrors.SourceUnavailable(ex.Message));
        }

        if (await repository.ExistsAsync(ExchangeRateSource.Tcmb, fetched.PublishedOn, ct))
            return Result.Success(new ExchangeRateRefreshResultDto(
                ExchangeRateRefreshOutcome.Unchanged, fetched.TryPerUsd, fetched.PublishedOn));

        var latest = await repository.GetLatestAsync(ct);
        if (latest is not null)
        {
            var change = latest.ChangePercentTo(fetched.TryPerUsd);
            if (change > options.Value.MaxChangePercent)
            {
                logger.LogError(
                    "Central bank rate {Rate} for {Date} is {Change:0.#}% away from {Previous}; refused.",
                    fetched.TryPerUsd, fetched.PublishedOn, change, latest.Rate);
                return Result.Failure<ExchangeRateRefreshResultDto>(
                    CurrencyErrors.RateRejected(fetched.TryPerUsd, latest.Rate, change));
            }

            // An older bulletin (clock skew, cached page) never replaces a newer one.
            if (fetched.PublishedOn < latest.PublishedOn)
                return Result.Success(new ExchangeRateRefreshResultDto(
                    ExchangeRateRefreshOutcome.Unchanged, latest.Rate, latest.PublishedOn));
        }

        repository.Add(ExchangeRate.Record(fetched.TryPerUsd, ExchangeRateSource.Tcmb, fetched.PublishedOn, DateTimeOffset.UtcNow));
        await unitOfWork.SaveChangesAsync(ct);
        rates.Invalidate();

        logger.LogInformation("USD/TRY {Rate} stored for {Date}.", fetched.TryPerUsd, fetched.PublishedOn);
        return Result.Success(new ExchangeRateRefreshResultDto(
            ExchangeRateRefreshOutcome.Updated, fetched.TryPerUsd, fetched.PublishedOn));
    }
}

// ============ Admin: status ============

public sealed record ExchangeRateHistoryItemDto(decimal TryPerUsd, DateOnly PublishedOn, DateTimeOffset RetrievedAtUtc);

public sealed record ExchangeRateStatusDto(
    string BaseCurrency,
    decimal? MarketRate, DateOnly? PublishedOn, DateTimeOffset? RetrievedAtUtc,
    decimal MarginPercent, decimal? ManualRate, DateTimeOffset? ManualRateSetAtUtc,
    decimal? EffectiveRate, bool IsStale,
    decimal? ExampleUsd, decimal? ExampleTry,
    IReadOnlyList<ExchangeRateHistoryItemDto> History);

public sealed record GetExchangeRateStatusQuery : IQuery<ExchangeRateStatusDto>;

public sealed class GetExchangeRateStatusQueryHandler(
    IExchangeRateRepository repository,
    IOptions<CurrencyOptions> options,
    IOptions<StoreOptions> storeOptions)
    : IQueryHandler<GetExchangeRateStatusQuery, ExchangeRateStatusDto>
{
    public const decimal ExampleUsd = 10m;

    public async Task<Result<ExchangeRateStatusDto>> Handle(GetExchangeRateStatusQuery q, CancellationToken ct)
    {
        var policy = await repository.GetPolicyAsync(ct);
        var history = await repository.ListRecentAsync(30, ct);
        var latest = history.FirstOrDefault();
        var effective = policy.EffectiveRate(latest?.Rate);

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
            TimeZoneInfo.FindSystemTimeZoneById(storeOptions.Value.TimeZoneId)).DateTime);
        var stale = policy.ManualRate is null
                    && (latest is null || today.DayNumber - latest.PublishedOn.DayNumber > options.Value.StaleAfterDays);

        var baseCurrency = storeOptions.Value.Currency;
        decimal? exampleTry = effective is { } rate && baseCurrency == CurrencyCodes.Usd
            ? PriceView.Create(CurrencyCodes.Try, baseCurrency, rate).FromBase(ExampleUsd)
            : null;

        return Result.Success(new ExchangeRateStatusDto(
            baseCurrency,
            latest?.Rate, latest?.PublishedOn, latest?.RetrievedAtUtc,
            policy.MarginPercent, policy.ManualRate, policy.ManualRateSetAtUtc,
            effective, stale,
            exampleTry is null ? null : ExampleUsd, exampleTry,
            history.Select(h => new ExchangeRateHistoryItemDto(h.Rate, h.PublishedOn, h.RetrievedAtUtc)).ToList()));
    }
}

// ============ Admin: margin and pinned rate ============

public sealed record SetExchangeMarginCommand(decimal MarginPercent) : ICommand, IAuditableCommand
{
    public string AuditEntityType => "ExchangeRatePolicy";
    public string? AuditEntityId => ExchangeRatePolicy.SingletonId.ToString();
}

public sealed class SetExchangeMarginCommandValidator : AbstractValidator<SetExchangeMarginCommand>
{
    public SetExchangeMarginCommandValidator()
    {
        RuleFor(x => x.MarginPercent).InclusiveBetween(0m, ExchangeRatePolicy.MaxMarginPercent);
    }
}

public sealed class SetExchangeMarginCommandHandler(
    IExchangeRateRepository repository, IExchangeRates rates, IUnitOfWork unitOfWork)
    : ICommandHandler<SetExchangeMarginCommand>
{
    public async Task<Result> Handle(SetExchangeMarginCommand c, CancellationToken ct)
    {
        var policy = await repository.GetPolicyAsync(ct);
        try
        {
            policy.SetMargin(c.MarginPercent, DateTimeOffset.UtcNow);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return Result.Failure(CurrencyErrors.InvalidMargin(ex.Message));
        }

        await unitOfWork.SaveChangesAsync(ct);
        rates.Invalidate();
        return Result.Success();
    }
}

/// Use this TRY-per-USD rate as is (no margin) until unpinned.
public sealed record PinExchangeRateCommand(decimal TryPerUsd) : ICommand, IAuditableCommand
{
    public string AuditEntityType => "ExchangeRatePolicy";
    public string? AuditEntityId => ExchangeRatePolicy.SingletonId.ToString();
}

public sealed class PinExchangeRateCommandValidator : AbstractValidator<PinExchangeRateCommand>
{
    public PinExchangeRateCommandValidator()
    {
        RuleFor(x => x.TryPerUsd).GreaterThan(0m).LessThan(ExchangeRate.MaxRate);
    }
}

public sealed class PinExchangeRateCommandHandler(
    IExchangeRateRepository repository, IExchangeRates rates, IUnitOfWork unitOfWork)
    : ICommandHandler<PinExchangeRateCommand>
{
    public async Task<Result> Handle(PinExchangeRateCommand c, CancellationToken ct)
    {
        var policy = await repository.GetPolicyAsync(ct);
        try
        {
            policy.PinRate(c.TryPerUsd, DateTimeOffset.UtcNow);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return Result.Failure(CurrencyErrors.InvalidRate(ex.Message));
        }

        await unitOfWork.SaveChangesAsync(ct);
        rates.Invalidate();
        return Result.Success();
    }
}

public sealed record UnpinExchangeRateCommand : ICommand, IAuditableCommand
{
    public string AuditEntityType => "ExchangeRatePolicy";
    public string? AuditEntityId => ExchangeRatePolicy.SingletonId.ToString();
}

public sealed class UnpinExchangeRateCommandHandler(
    IExchangeRateRepository repository, IExchangeRates rates, IUnitOfWork unitOfWork)
    : ICommandHandler<UnpinExchangeRateCommand>
{
    public async Task<Result> Handle(UnpinExchangeRateCommand c, CancellationToken ct)
    {
        var policy = await repository.GetPolicyAsync(ct);
        policy.UnpinRate(DateTimeOffset.UtcNow);
        await unitOfWork.SaveChangesAsync(ct);
        rates.Invalidate();
        return Result.Success();
    }
}

// ============ Public: what the currency switcher needs ============

public sealed record CurrencyChoiceDto(string Code, string Symbol, int Decimals);

public sealed record CurrencyInfoDto(
    string Current, string BaseCurrency, IReadOnlyList<CurrencyChoiceDto> Available,
    decimal? TryPerUsd, DateOnly? RateDate);

public sealed record GetCurrencyInfoQuery : IQuery<CurrencyInfoDto>;

public sealed class GetCurrencyInfoQueryHandler(IPriceViews priceViews, IExchangeRates rates)
    : IQueryHandler<GetCurrencyInfoQuery, CurrencyInfoDto>
{
    public async Task<Result<CurrencyInfoDto>> Handle(GetCurrencyInfoQuery q, CancellationToken ct)
    {
        var view = await priceViews.ForRequestAsync(ct);
        var snapshot = await rates.GetCurrentAsync(ct);
        var baseCurrency = priceViews.Base.Currency;

        // Without a rate only the base currency can be offered.
        var available = snapshot.EffectiveRate is null ? [baseCurrency] : CurrencyCodes.All;

        return Result.Success(new CurrencyInfoDto(
            view.Currency, baseCurrency,
            available.Select(c => new CurrencyChoiceDto(c, CurrencyCodes.Symbol(c), c == CurrencyCodes.Try ? 0 : 2)).ToList(),
            snapshot.EffectiveRate, snapshot.IsPinned ? null : snapshot.PublishedOn));
    }
}
