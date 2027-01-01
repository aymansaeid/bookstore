using BookStore.Application.Abstractions.Messaging;
using BookStore.Application.Abstractions.Repositories;
using BookStore.Application.Common;
using BookStore.Application.Currencies;
using BookStore.Application.Orders;
using BookStore.Domain.Currencies;
using FluentValidation;
using Microsoft.Extensions.Options;

namespace BookStore.Application.Payments.Queries;

/// Currency: the one the order will be paid in (null → the request's).
public sealed record GetPaymentMethodsQuery(string? CountryCode, decimal? Total, string? Currency = null) : IQuery<PaymentMethodsDto>;

public sealed class GetPaymentMethodsQueryHandler(IOptions<PaymentMethodOptions> options, ICurrencyContext currencyContext)
    : IQueryHandler<GetPaymentMethodsQuery, PaymentMethodsDto>
{
    public Task<Result<PaymentMethodsDto>> Handle(GetPaymentMethodsQuery query, CancellationToken ct)
    {
        var o = options.Value;
        var currency = CurrencyCodes.TryNormalize(query.Currency, out var requested) ? requested : currencyContext.Current;

        // Switched-off methods aren't listed at all; switched-on ones say why
        // they can't be used for this address or total.
        var methods = PaymentMethodPolicy.DisplayOrder
            .Where(m => PaymentMethodPolicy.IsEnabled(m, o))
            .Select(m => PaymentMethodPolicy.Check(m, query.CountryCode, query.Total, currency, o))
            .Select(a => new PaymentMethodOptionDto(a.Method, a.Available, a.UnavailableReason))
            .ToList();

        return Task.FromResult(Result.Success(new PaymentMethodsDto(
            methods,
            o.TransferHoldHours,
            o.CashOnDeliveryMaxTotal > 0 ? o.CashOnDeliveryMaxTotal : null,
            !string.IsNullOrWhiteSpace(o.WhatsAppNumber))));
    }
}

public sealed record GetPaymentInstructionsQuery(string OrderNumber, string Email) : IQuery<PaymentInstructionsDto>;

public sealed class GetPaymentInstructionsQueryValidator : AbstractValidator<GetPaymentInstructionsQuery>
{
    public GetPaymentInstructionsQueryValidator()
    {
        RuleFor(x => x.OrderNumber).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(320);
    }
}

public sealed class GetPaymentInstructionsQueryHandler(
    IOrderRepository orderRepository, IOptions<PaymentMethodOptions> options)
    : IQueryHandler<GetPaymentInstructionsQuery, PaymentInstructionsDto>
{
    public async Task<Result<PaymentInstructionsDto>> Handle(GetPaymentInstructionsQuery query, CancellationToken ct)
    {
        var order = await orderRepository.GetByOrderNumberAsync(query.OrderNumber.Trim().ToUpperInvariant(), ct);

        // Same answer for a wrong number or a wrong email, like tracking.
        var emailMatches = order is not null
            && string.Equals(order.CustomerEmail, query.Email.Trim().ToLowerInvariant(), StringComparison.Ordinal);

        return emailMatches
            ? Result.Success(ManualPayments.Instructions(order!, options.Value))
            : Result.Failure<PaymentInstructionsDto>(OrderErrors.TrackingNotFound);
    }
}