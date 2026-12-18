using BookStore.Application.Abstractions.Payments;

namespace BookStore.Infrastructure.Payments;

/// Payments:Provider = None: no card gateway at all (manual payments only).
/// Old card sessions are treated as gone, so cancelling them still works.
public sealed class DisabledPaymentGateway : IPaymentGateway
{
    public Task<CheckoutSessionResult> CreateCheckoutSessionAsync(
        CreateCheckoutSessionRequest request, CancellationToken ct = default) =>
        throw new InvalidOperationException("Card payments are switched off (Payments:Provider = None).");

    public Task<ExpireSessionResult> ExpireSessionAsync(string sessionId, CancellationToken ct = default) =>
        Task.FromResult(new ExpireSessionResult(ExpireSessionOutcome.NotFound));

    public Task<RefundResult> RefundAsync(RefundRequest request, CancellationToken ct = default) =>
        throw new InvalidOperationException("No card gateway is configured: refund this payment manually.");
}