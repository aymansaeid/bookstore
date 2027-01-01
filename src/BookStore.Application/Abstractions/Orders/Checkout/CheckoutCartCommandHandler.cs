using BookStore.Application.Abstractions;
using BookStore.Application.Abstractions.Messaging;
using BookStore.Application.Abstractions.Payments;
using BookStore.Application.Abstractions.Repositories;
using BookStore.Application.Common;
using BookStore.Application.Currencies;
using BookStore.Application.Legal;
using BookStore.Application.Payments;
using BookStore.Application.Returns;
using BookStore.Domain.Books;
using BookStore.Domain.Common;
using BookStore.Domain.Coupons;
using BookStore.Domain.Currencies;
using BookStore.Domain.Customers;
using BookStore.Domain.Legal;
using BookStore.Domain.Orders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BookStore.Application.Orders.Checkout;

public sealed class CheckoutCartCommandHandler(
    IBookRepository bookRepository,
    IOrderRepository orderRepository,
    ICouponRepository couponRepository,
    IShippingZoneRepository shippingZoneRepository,
    ICustomerRepository customerRepository,
    IPaymentGateway paymentGateway,
    ILegalDocumentRepository legalDocumentRepository,
    IOrderLegalRecordRepository orderLegalRecordRepository,
    IUnitOfWork unitOfWork,
    IOptions<StoreOptions> storeOptions,
    IOptions<PaymentOptions> paymentOptions,
        IOptions<PaymentMethodOptions> paymentMethodOptions,
    IOptions<ReturnOptions> returnOptions,
    ILogger<CheckoutCartCommandHandler> logger,
    PathDiscountCalculator pathDiscountCalculator,
    ILanguageContext languageContext,
    LegalDocumentResolver legalResolver,
    IPriceViews priceViews)
    : ICommandHandler<CheckoutCartCommand, CheckoutCartResponse>
{
    public async Task<Result<CheckoutCartResponse>> Handle(CheckoutCartCommand command, CancellationToken ct)
    {
        var store = storeOptions.Value;
        var payments = paymentOptions.Value;
        var isPickup = CheckoutCartCommandValidator.IsPickup(command);

        // 0a. Idempotent replay.
        var previous = await orderRepository.GetByIdempotencyKeyAsync(command.IdempotencyKey, ct);
        if (previous is not null)
        {
            var sameRequester = previous.CustomerEmail == command.CustomerEmail.Trim().ToLowerInvariant();

            // Manual orders have no payment page to return to: the same key
            // always gets the same order and its payment instructions back,
            // whatever its status, so a retry can never create a second order.
            if (sameRequester && previous.IsManualPayment)
                return Result.Success(ManualPayments.ToCheckoutResponse(previous, paymentMethodOptions.Value));

            if (sameRequester
                && previous.Status == OrderStatus.PendingPayment
                && previous.CheckoutUrl is not null
                && previous.CheckoutExpiresAtUtc is { } previousExpiry)
            {
                return Result.Success(new CheckoutCartResponse(previous.OrderNumber, previous.CheckoutUrl, previousExpiry));
            }

            return Result.Failure<CheckoutCartResponse>(CheckoutErrors.IdempotencyKeyReused);
        }

        // 0d. Is this payment method switched on at all? Country and total
        // are checked once the order is built (step 8m).
        var paymentMethod = command.PaymentMethod ?? PaymentMethod.Card;
        var methodOptions = paymentMethodOptions.Value;

        if (!PaymentMethodPolicy.IsEnabled(paymentMethod, methodOptions))
            return Result.Failure<CheckoutCartResponse>(
                CheckoutErrors.PaymentMethodUnavailable(paymentMethod, PaymentMethodPolicy.Disabled));

        // 0e. The currency the order is priced and paid in: the body's
        // "currency", else X-Currency / the language default. Every amount
        // below is converted at this ONE rate, the same the quote used.
        var priced = await priceViews.ForPaymentAsync(command.Currency, ct);
        if (priced.IsFailure)
            return Result.Failure<CheckoutCartResponse>(priced.Error);
        var prices = priced.Value;
        // 0b. The checkout language: the body's "language" when sent, else
        // Accept-Language. It becomes the order's language (emails, links) and
        // decides which legal texts the buyer must accept.
        var orderLanguage = Languages.TryParse(command.Language, out var requestedLanguage)
            ? requestedLanguage
            : languageContext.Current;
        var language = orderLanguage.Code();

        var contract = await legalResolver.ResolveAsync(LegalDocumentType.DistanceSalesContract, orderLanguage, ct);
        var preInformation = await legalResolver.ResolveAsync(LegalDocumentType.PreInformationForm, orderLanguage, ct);

        var requiredTerms = CheckoutTerms.RequiredVersion(contract, preInformation, orderLanguage, payments.CurrentTermsVersion);
        if (requiredTerms.IsFailure)
            return Result.Failure<CheckoutCartResponse>(requiredTerms.Error);

        var requiredTermsVersion = requiredTerms.Value;

        if (!string.Equals(command.AcceptedTermsVersion, requiredTermsVersion, StringComparison.Ordinal))
            return Result.Failure<CheckoutCartResponse>(CheckoutErrors.TermsOutdated(requiredTermsVersion));

        // 0c. Options that need no data: refuse early.
        if (isPickup && !store.Pickup.Enabled)
            return Result.Failure<CheckoutCartResponse>(CheckoutErrors.ShippingMethodUnavailable(CheckoutPricing.PickupCode));
        if (command.GiftWrap && !store.GiftWrap.Enabled)
            return Result.Failure<CheckoutCartResponse>(CheckoutErrors.GiftWrapUnavailable);

        // 1. Customer and contact/address (read-only).
        Customer? customer = null;
        if (command.CustomerId is { } customerId)
        {
            customer = await customerRepository.GetByIdAsync(customerId, ct);
            if (customer is null || !customer.IsActive)
                return Result.Failure<CheckoutCartResponse>(CheckoutErrors.CustomerNotFound);
        }

        string recipientName, phone, countryCode;
        Address? deliveryAddress = null;

        if (command.SavedAddressId is { } savedAddressId)
        {
            var saved = customer?.Addresses.FirstOrDefault(a => a.Id == savedAddressId);
            if (saved is null)
                return Result.Failure<CheckoutCartResponse>(CheckoutErrors.SavedAddressNotFound);

            recipientName = saved.RecipientName;
            phone = saved.Phone;
            countryCode = saved.CountryCode;
            if (!isPickup)
                deliveryAddress = saved.ToOrderAddress();
        }
        else
        {
            var dto = command.ShippingAddress!;
            recipientName = dto.RecipientName;
            phone = dto.Phone;
            countryCode = string.IsNullOrWhiteSpace(dto.CountryCode) ? store.Pickup.CountryCode : dto.CountryCode.ToUpperInvariant();

            if (!isPickup)
                deliveryAddress = Address.Create(
                    dto.RecipientName, dto.Phone, dto.Line1, dto.Line2,
                    dto.City, dto.StateOrProvince, dto.PostalCode, dto.CountryCode);
        }

        // Pickup: the "delivery" address is the shop, with the collector's
        // name and phone, so packing lists and labels are always correct.
        var address = deliveryAddress ?? Address.Create(
            recipientName, phone, store.Pickup.AddressLine1, null,
            store.Pickup.City, null, store.Pickup.PostalCode, store.Pickup.CountryCode);

        var customerEmail = customer?.Email ?? command.CustomerEmail;

        // 2. Books (read-only).
        var lineData = new List<(Book Book, int Quantity)>();
        foreach (var line in command.Lines)
        {
            var book = await bookRepository.GetByIdAsync(line.BookId, ct);
            if (book is null || !book.IsActive)
                return Result.Failure<CheckoutCartResponse>(CheckoutErrors.BookNotFound(line.BookId));

            if (book.AvailableToSell < line.Quantity)
                return Result.Failure<CheckoutCartResponse>(CheckoutErrors.InsufficientStock(line.BookId));

            lineData.Add((book, line.Quantity));
        }

        // 3. Coupon (in memory).
        Coupon? coupon = null;
        if (!string.IsNullOrWhiteSpace(command.CouponCode))
        {
            coupon = await couponRepository.GetByCodeAsync(command.CouponCode, ct);
            if (coupon is null)
                return Result.Failure<CheckoutCartResponse>(CheckoutErrors.CouponInvalid(command.CouponCode));

            try
            {
                coupon.ValidateForRedemption();
            }
            catch (Exception ex) when (ex is CouponInactiveException
                or CouponExpiredException or CouponUsageLimitReachedException)
            {
                return Result.Failure<CheckoutCartResponse>(CheckoutErrors.CouponInvalid(command.CouponCode));
            }
        }

        // 4a. Path discount, priced exactly as the path page priced it. Refuse
        // rather than silently charge more than the customer was shown.
        // Unit prices in the order's currency, converted once: exactly the
        // numbers on the cards and in the quote.
        var unitPrices = lineData.ToDictionary(l => l.Book.Id, l => prices.Convert(l.Book.Price));
        var subtotal = lineData.Aggregate(
            Money.Zero(prices.Currency), (sum, l) => sum.Add(unitPrices[l.Book.Id].MultiplyBy(l.Quantity)));

        var pathDiscount = await pathDiscountCalculator.CalculateAsync(
            command.ReadingPathId, customer?.Id, lineData.Select(l => l.Book.Id).ToHashSet(), prices, ct);

        if (command.ReadingPathId is not null && !pathDiscount.Applies)
            return Result.Failure<CheckoutCartResponse>(CheckoutErrors.PathDiscountNotApplicable(
                pathDiscount.Problem ?? PathDiscountRules.PathUnavailable, pathDiscount.MissingBookIds));

        // 4b. Coupon on what's left after the path discount; shipping from what's
        // left after both.
        var afterPath = subtotal.Subtract(pathDiscount.Amount);
        var merchandiseTotal = afterPath.Subtract(CheckoutPricing.Discount(coupon, afterPath, prices));

        var zone = isPickup ? null : await shippingZoneRepository.GetByCountryCodeAsync(countryCode, ct);
        if (!isPickup && zone is null)
            return Result.Failure<CheckoutCartResponse>(CheckoutErrors.ShippingZoneNotFound(countryCode));

        var requestedMethod = (command.ShippingMethod ?? CheckoutPricing.StandardCode).Trim().ToLowerInvariant();
        var shippingChoice = CheckoutPricing
            .ShippingOptions(zone, merchandiseTotal, store.Pickup, countryCode, prices, orderLanguage)
            .FirstOrDefault(o => o.Code == requestedMethod);

        if (shippingChoice is null)
            return Result.Failure<CheckoutCartResponse>(CheckoutErrors.ShippingMethodUnavailable(requestedMethod));

        // 5. First real mutation: reserve stock.
        var reserved = new List<(int BookId, int Quantity)>();
        foreach (var (book, quantity) in lineData)
        {
            if (!await bookRepository.TryReserveStockAsync(book.Id, quantity, ct))
            {
                await CompensateAsync(reserved, redeemedCouponCode: null, sessionId: null, ct);
                return Result.Failure<CheckoutCartResponse>(CheckoutErrors.InsufficientStock(book.Id));
            }

            reserved.Add((book.Id, quantity));
        }

        // 6. Redeem the coupon.
        string? redeemedCouponCode = null;
        if (coupon is not null)
        {
            if (!await couponRepository.TryRedeemAsync(coupon.Code, ct))
            {
                await CompensateAsync(reserved, redeemedCouponCode: null, sessionId: null, ct);
                return Result.Failure<CheckoutCartResponse>(CheckoutErrors.CouponInvalid(coupon.Code));
            }

            redeemedCouponCode = coupon.Code;
        }

        // 7. Build the order.
        var order = Order.Create(
            customerEmail, address, prices.Currency,
            command.IdempotencyKey, requiredTermsVersion, command.ClientIp);

        order.SetLanguage(orderLanguage);

        // A lira order remembers its rate: reports and loyalty count it in dollars.
        if (prices.IsConverted && prices.Currency == CurrencyCodes.Try && prices.TryPerUsd is { } rate)
            order.SetExchangeRate(rate);

        if (customer is not null)
            order.AssignToCustomer(customer.Id);

        foreach (var (book, quantity) in lineData)
            order.AddLine(book.Id, book.Title, quantity, unitPrices[book.Id]);

        if (pathDiscount.Applies)
            order.ApplyPathDiscount(pathDiscount.ReadingPathId!.Value, pathDiscount.Amount);

        if (coupon is not null)
            order.ApplyDiscount(coupon.Code, CheckoutPricing.Discount(coupon, order.Subtotal.Subtract(order.PathDiscountAmount), prices));

        order.SetShippingMethod(shippingChoice.Code, shippingChoice.DisplayName, shippingChoice.Price);

        if (command.GiftWrap)
            order.AddGiftWrap(CheckoutPricing.GiftWrapFee(store.GiftWrap, prices), command.GiftMessage);

        // The exact text this buyer saw, filled in with this order's details,
        // rendered in each document's own language.
        var legalRecords = new[] { preInformation, contract }
            .Where(document => document is not null)
            .Select(document => OrderLegalRecord.Create(
                order.OrderNumber, document!,
                LegalTemplateRenderer.RenderDocument(
                    document!, LegalContextFactory.FromOrder(order, document!.Language, store, returnOptions.Value.WindowDays))))
            .ToList();

        if (legalRecords.Count == 0)
            logger.LogWarning("Order {OrderNumber} placed with no published legal documents.", order.OrderNumber);

        // 8m. Manual payment (bank transfer / cash on delivery): no gateway.
        if (paymentMethod.IsManual())
        {
            var availability = PaymentMethodPolicy.Check(
                paymentMethod, order.ShippingAddress.CountryCode, order.Total.Amount, order.Total.Currency, methodOptions);

            Error? refusal = !availability.Available
                ? CheckoutErrors.PaymentMethodUnavailable(paymentMethod, availability.UnavailableReason!)
                : command.ConfirmedTotal != order.Total.Amount
                    ? CheckoutErrors.TotalChanged(order.Total.Amount, order.Total.Currency)
                    : null;

            if (refusal is not null)
            {
                await CompensateAsync(reserved, redeemedCouponCode, sessionId: null, ct);
                return Result.Failure<CheckoutCartResponse>(refusal);
            }

            DateTimeOffset? paymentDue = paymentMethod == PaymentMethod.BankTransfer
                ? DateTimeOffset.UtcNow.AddHours(methodOptions.TransferHoldHours)
                : null;

            try
            {
                order.PlaceWithManualPayment(paymentMethod, command.Channel, paymentDue);
                orderRepository.Add(order);

                foreach (var record in legalRecords)
                    orderLegalRecordRepository.Add(record);

                await unitOfWork.SaveChangesAsync(ct);
            }
            catch
            {
                await CompensateAsync(reserved, redeemedCouponCode, sessionId: null, ct);
                throw;
            }

            logger.LogInformation("Order {OrderNumber} placed: {Method} via {Channel}.",
                order.OrderNumber, paymentMethod, command.Channel);

            return Result.Success(ManualPayments.ToCheckoutResponse(order, methodOptions));
        }

        // 8. Payment session.
        var orderQuery = $"?order={Uri.EscapeDataString(order.OrderNumber)}";
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(payments.CheckoutSessionMinutes);

        CheckoutSessionResult session;
        try
        {
            // Book names on the payment page in the buyer's language.
            var paymentTitles = lineData
                .Select(x => x.Item1)
                .DistinctBy(b => b.Id)
                .ToDictionary(b => b.Id, b => b.TextIn(orderLanguage).Title);

            session = await paymentGateway.CreateCheckoutSessionAsync(new CreateCheckoutSessionRequest(
                order.OrderNumber,
                order.CustomerEmail,
                order.Lines.Select(l => new CheckoutLineItem(
                    paymentTitles.GetValueOrDefault(l.BookId, l.BookTitleSnapshot), l.UnitPriceAtPurchase.Amount, l.Quantity)).ToList(),
                order.ShippingCost.Amount,
                order.DiscountAmount.Amount,
                order.Total.Amount,
                order.Total.Currency,
                StorefrontLinks.For(store, orderLanguage, payments.SuccessPath + orderQuery),
                StorefrontLinks.For(store, orderLanguage, payments.CancelPath + orderQuery),
                expiresAt,
                command.IdempotencyKey,
                order.GiftWrapFee.Amount), ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Payment session creation failed for order {OrderNumber}", order.OrderNumber);
            await CompensateAsync(reserved, redeemedCouponCode, sessionId: null, ct);
            return Result.Failure<CheckoutCartResponse>(CheckoutErrors.PaymentGatewayFailure);
        }

        // 9. Persist; the session dies with a failed save.
        try
        {
            order.AttachCheckoutSession(session.SessionId, session.CheckoutUrl, session.ExpiresAtUtc);
            orderRepository.Add(order);

            // Same SaveChanges as the order: an order never exists without the
            // documents its buyer accepted.
            foreach (var record in legalRecords)
                orderLegalRecordRepository.Add(record);

            await unitOfWork.SaveChangesAsync(ct);
        }
        catch
        {
            await CompensateAsync(reserved, redeemedCouponCode, session.SessionId, ct);
            throw;
        }

        return Result.Success(new CheckoutCartResponse(order.OrderNumber, session.CheckoutUrl, session.ExpiresAtUtc));
    }

    private async Task CompensateAsync(
        List<(int BookId, int Quantity)> reserved, string? redeemedCouponCode, string? sessionId, CancellationToken ct)
    {
        if (sessionId is not null)
        {
            try { await paymentGateway.ExpireSessionAsync(sessionId, ct); }
            catch (Exception ex) { logger.LogError(ex, "Failed to expire orphaned checkout session {SessionId}", sessionId); }
        }

        foreach (var (bookId, quantity) in reserved)
        {
            try { await bookRepository.ReleaseReservationAsync(bookId, quantity, ct); }
            catch (Exception ex) { logger.LogError(ex, "Failed to release reservation for book {BookId}", bookId); }
        }

        if (redeemedCouponCode is not null)
        {
            try { await couponRepository.ReleaseRedemptionAsync(redeemedCouponCode, ct); }
            catch (Exception ex) { logger.LogError(ex, "Failed to release coupon redemption for {Code}", redeemedCouponCode); }
        }
    }
}