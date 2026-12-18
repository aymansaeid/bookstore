using BookStore.Application.Abstractions.Emails;
using BookStore.Application.Abstractions.Outbox;
using BookStore.Application.Abstractions.Repositories;
using BookStore.Application.Common;
using BookStore.Application.Emails;
using BookStore.Application.Payments;
using BookStore.Domain.Legal;
using BookStore.Domain.Orders.Events;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BookStore.Application.Outbox.Handlers;

/// The invoice, sent the moment a manual order is placed. The event is raised
/// before the order has an Id, so it's loaded by number.
public sealed class OrderPlacedInvoiceEmailHandler(
    IOrderRepository orderRepository,
    IEmailSender emailSender,
    IOptions<StoreOptions> storeOptions,
    IOptions<PaymentMethodOptions> paymentMethodOptions,
    ILogger<OrderPlacedInvoiceEmailHandler> logger) : IOutboxMessageHandler
{
    public string MessageType => nameof(OrderPlacedDomainEvent);

    public async Task HandleAsync(string payloadJson, CancellationToken ct)
    {
        var e = OutboxSerialization.Deserialize<OrderPlacedDomainEvent>(payloadJson);

        var order = await orderRepository.GetByOrderNumberAsync(e.OrderNumber, ct);
        if (order is null)
        {
            logger.LogWarning("Order {OrderNumber} no longer exists; skipping invoice email.", e.OrderNumber);
            return;
        }

        await emailSender.SendAsync(
            ManualPaymentEmailTemplates.OrderPlaced(order, storeOptions.Value, paymentMethodOptions.Value), ct);
    }
}

/// No gateway means nobody else tells the store: every admin gets the order,
/// with the phone number for the cash-on-delivery call.
public sealed class OrderPlacedAdminAlertHandler(
    IOrderRepository orderRepository,
    IAdminUserRepository adminUserRepository,
    IEmailSender emailSender,
    IOptions<StoreOptions> storeOptions) : IOutboxMessageHandler
{
    public string MessageType => nameof(OrderPlacedDomainEvent);

    public async Task HandleAsync(string payloadJson, CancellationToken ct)
    {
        var e = OutboxSerialization.Deserialize<OrderPlacedDomainEvent>(payloadJson);

        var order = await orderRepository.GetByOrderNumberAsync(e.OrderNumber, ct);
        if (order is null)
            return;

        foreach (var admin in await adminUserRepository.ListActiveEmailsAsync(ct))
            await emailSender.SendAsync(ManualPaymentEmailTemplates.NewOrderForAdmin(admin, order, storeOptions.Value), ct);
    }
}

/// Cash on delivery confirmed by phone: the same confirmation email (with the
/// accepted contract attached) that a paid order gets.
public sealed class OrderConfirmedEmailHandler(
    IOrderRepository orderRepository,
    IEmailSender emailSender,
    IOptions<StoreOptions> storeOptions,
    IOrderLegalRecordRepository legalRecordRepository,
    ILogger<OrderConfirmedEmailHandler> logger) : IOutboxMessageHandler
{
    public string MessageType => nameof(OrderConfirmedDomainEvent);

    public async Task HandleAsync(string payloadJson, CancellationToken ct)
    {
        var e = OutboxSerialization.Deserialize<OrderConfirmedDomainEvent>(payloadJson);

        var order = await orderRepository.GetByIdAsync(e.OrderId, ct);
        if (order is null)
        {
            logger.LogWarning("Order {OrderId} no longer exists; skipping confirmation email.", e.OrderId);
            return;
        }

        var records = await legalRecordRepository.ListByOrderNumberAsync(order.OrderNumber, ct);

        var message = OrderEmailTemplates.OrderConfirmation(order, storeOptions.Value, includesLegalDocuments: records.Count > 0)
            with
        {
            Attachments = records.Select(r => new EmailAttachment(
                $"{FileSlug(r.DocumentType)}-{order.OrderNumber}-v{r.Version}.html",
                "text/html; charset=utf-8",
                System.Text.Encoding.UTF8.GetBytes(r.RenderedHtml))).ToList()
        };

        await emailSender.SendAsync(message, ct);
    }

    private static string FileSlug(LegalDocumentType type) => type switch
    {
        LegalDocumentType.DistanceSalesContract => "distance-sales-contract",
        LegalDocumentType.PreInformationForm => "pre-information-form",
        _ => type.ToString().ToLowerInvariant()
    };
}

public sealed class OrderPaymentExpiredEmailHandler(
    IOrderRepository orderRepository,
    IEmailSender emailSender,
    IOptions<StoreOptions> storeOptions) : IOutboxMessageHandler
{
    public string MessageType => nameof(OrderPaymentExpiredDomainEvent);

    public async Task HandleAsync(string payloadJson, CancellationToken ct)
    {
        var e = OutboxSerialization.Deserialize<OrderPaymentExpiredDomainEvent>(payloadJson);

        var order = await orderRepository.GetByIdAsync(e.OrderId, ct);
        if (order is not null)
            await emailSender.SendAsync(ManualPaymentEmailTemplates.PaymentExpired(order, storeOptions.Value), ct);
    }
}

/// The existing admin alert covers PAID orders a customer cancels. A
/// cash-on-delivery order the store already confirmed may be in a box too.
public sealed class ConfirmedCodCancelledByCustomerAdminHandler(
    IOrderRepository orderRepository,
    IAdminUserRepository adminUserRepository,
    IEmailSender emailSender,
    IOptions<StoreOptions> storeOptions) : IOutboxMessageHandler
{
    public string MessageType => nameof(OrderCancelledDomainEvent);

    public async Task HandleAsync(string payloadJson, CancellationToken ct)
    {
        var e = OutboxSerialization.Deserialize<OrderCancelledDomainEvent>(payloadJson);
        if (!e.ByCustomer || e.WasPaid)
            return;

        var order = await orderRepository.GetByIdAsync(e.OrderId, ct);
        if (order?.ConfirmedAtUtc is null)
            return;

        foreach (var admin in await adminUserRepository.ListActiveEmailsAsync(ct))
            await emailSender.SendAsync(
                AdminEmailTemplates.OrderCancelledByCustomer(admin, e.OrderNumber, storeOptions.Value), ct);
    }
}