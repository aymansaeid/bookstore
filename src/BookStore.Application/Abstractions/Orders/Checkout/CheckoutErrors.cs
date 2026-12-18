using BookStore.Application.Common;
using BookStore.Domain.Orders;

namespace BookStore.Application.Orders.Checkout;

public static class CheckoutErrors
{
    public static Error BookNotFound(int bookId) =>
        Error.NotFound("Checkout.BookNotFound", $"Book {bookId} was not found.");

    public static Error InsufficientStock(int bookId) =>
        Error.Conflict("Checkout.InsufficientStock", $"Book {bookId} does not have enough stock available.");

    public static Error ShippingZoneNotFound(string countryCode) =>
        Error.Validation("Checkout.ShippingZoneNotSupported", $"We currently don't ship to '{countryCode}'.");

    public static Error CouponInvalid(string code) =>
        Error.Validation("Checkout.CouponInvalid", $"Coupon '{code}' is not valid.");

    public static Error PaymentGatewayFailure =>
        Error.Failure("Checkout.PaymentGatewayFailure", "Could not start payment. Please try again.");

    public static Error CustomerNotFound =>
        Error.Unauthorized("Checkout.CustomerNotFound", "Your session is no longer valid. Please sign in again.");

    public static Error SavedAddressNotFound =>
        Error.NotFound("Checkout.SavedAddressNotFound", "That saved address was not found.");

    public static Error TermsOutdated(string currentVersion) =>
        Error.Validation("Checkout.TermsOutdated",
            $"The terms of sale have been updated (version {currentVersion}). Please review and accept them again.");

    public static Error IdempotencyKeyReused =>
        Error.Conflict("Checkout.IdempotencyKeyReused",
            "This checkout key was already used for a different request. Generate a new key and try again.");
    public static Error ShippingMethodUnavailable(string code) =>
    Error.Validation("Checkout.ShippingMethodUnavailable", $"Shipping method '{code}' isn't available for this address.");

    public static Error GiftWrapUnavailable =>
        Error.Validation("Checkout.GiftWrapUnavailable", "Gift wrapping isn't available right now.");

    public static Error PathDiscountNotApplicable(string problem, IReadOnlyList<int> missingBookIds) =>
    Error.Validation(problem, missingBookIds.Count > 0
        ? $"The reading path discount needs these books in the cart: {string.Join(", ", missingBookIds)}."
        : "The reading path discount can't be applied to this cart.");

    public static Error PaymentMethodUnavailable(PaymentMethod method, string reason) =>
    Error.Validation("Checkout.PaymentMethodUnavailable",
        $"{method} isn't available for this order ({reason}).");

    public static Error TotalChanged(decimal currentTotal, string currency) =>
        Error.Conflict("Checkout.TotalChanged",
            $"The order total is now {currentTotal:0.00} {currency}. Review it and confirm again.");
}