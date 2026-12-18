using BookStore.Application.Abstractions;
using BookStore.Application.Abstractions.Payments;
using BookStore.Application.Abstractions.Repositories;
using BookStore.Application.Common;
using BookStore.Domain.Inventory;
using BookStore.Domain.Orders;

namespace BookStore.Application.Orders;

public sealed record CancellationActor(int? AdminUserId, bool ByCustomer)
{
    public static readonly CancellationActor Customer = new(null, true);
    public static CancellationActor Admin(int? adminUserId) => new(adminUserId, false);
}

/// The single cancellation path used by BOTH the admin and the customer
/// endpoints. Cancelling touches money, stock and coupons, so it must never
/// exist in two slightly different versions.
public sealed class OrderCancellation(
    IBookRepository bookRepository,
    ICouponRepository couponRepository,
    IStockMovementRepository stockMovementRepository,
    IPaymentGateway paymentGateway,
    IUnitOfWork unitOfWork)
{
    public async Task<Result> CancelAsync(Order order, string reason, CancellationActor actor, CancellationToken ct)
    {
        // Customers can stop anything that hasn't left the shop. Only the store
        // can cancel a cash-on-delivery parcel that's out (refused at the door).
        if (actor.ByCustomer && !order.CanBeCancelledByCustomer)
            return Result.Failure(order.Status is OrderStatus.Shipped or OrderStatus.Delivered
                ? OrderErrors.AlreadyShipped
                : OrderErrors.InvalidStatus(order.Status, "cancel"));

        if (!order.CanBeCancelled)
            return Result.Failure(OrderErrors.InvalidStatus(order.Status, "cancel"));

        var wasPaid = order.Status == OrderStatus.Paid;

        // Has the reservation already become a sale? Paid, cash on delivery
        // confirmed by the store, or a COD parcel out for delivery: the books
        // go back on the shelf. Otherwise the reservation is simply released.
        var stockWasSold = wasPaid || order.Status == OrderStatus.Confirmed || order.IsCodOutForDelivery;
        var leftTheShop = order.ShippedAtUtc is not null;

        // Pending card checkout: close the payment session FIRST, so nobody can
        // pay after the stock is released. If payment just went through, stop.
        if (order.Status == OrderStatus.PendingPayment && order.CheckoutSessionId is { } sessionId)
        {
            var expiry = await paymentGateway.ExpireSessionAsync(sessionId, ct);
            if (expiry.Outcome == ExpireSessionOutcome.AlreadyCompleted)
                return Result.Failure(OrderErrors.PaymentJustCompleted);
        }

        // Paid by card: refund BEFORE the database work, keyed to the order, so
        // a retry after a failed save returns the same refund, never a second.
        // Paid by bank transfer: the store sends the money back itself.
        RefundResult? refund = null;
        if (wasPaid && order.PaymentMethod == PaymentMethod.Card)
        {
            if (order.PaymentReference is null)
                return Result.Failure(OrderErrors.NoPaymentReference);

            refund = await paymentGateway.RefundAsync(new RefundRequest(
                order.PaymentReference, order.Total.Amount, order.Total.Currency,
                reason, IdempotencyKey: $"cancel-refund-{order.Id}"), ct);
        }

        await using var transaction = await unitOfWork.BeginTransactionAsync(ct);

        order.Cancel(reason, actor.ByCustomer);

        if (refund is not null)
            order.RecordRefund(refund.RefundReference);

        var who = actor.ByCustomer ? "by the customer" : "by the store";
        var when = leftTheShop ? "after shipping (refused or returned)" : "before shipping";

        foreach (var line in order.Lines)
        {
            if (stockWasSold)
            {
                await bookRepository.RestockAsync(line.BookId, line.Quantity, ct);

                stockMovementRepository.Add(StockMovement.Create(
                    line.BookId, line.Quantity, StockMovementReason.CancellationRestock,
                    $"Order {order.OrderNumber} cancelled {who} {when}",
                    orderId: order.Id, adminUserId: actor.AdminUserId));
            }
            else
            {
                await bookRepository.ReleaseReservationAsync(line.BookId, line.Quantity, ct);
            }
        }

        if (order.AppliedCouponCode is not null)
            await couponRepository.ReleaseRedemptionAsync(order.AppliedCouponCode, ct);

        await unitOfWork.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return Result.Success();
    }
}