using BookStore.Application.Abstractions;
using BookStore.Application.Abstractions.Auditing;
using BookStore.Application.Abstractions.Messaging;
using BookStore.Application.Abstractions.Repositories;
using BookStore.Application.Common;
using BookStore.Domain.Inventory;
using BookStore.Domain.Orders;
using FluentValidation;

namespace BookStore.Application.Orders.Commands;

public static class ManualPaymentErrors
{
    public static Error TransferAmountShort(decimal received, decimal total, string currency) =>
        Error.Conflict("Order.TransferAmountShort",
            $"Received {received:0.00} {currency}, but the order total is {total:0.00} {currency}. " +
            "Ask the customer for the difference, or confirm again with acceptShortfall.");
}

/// Reserved books become sold books, with a ledger line each: the same thing
/// a card payment does, for the moment a manual order is really happening.
internal static class ManualOrderStock
{
    public static async Task ConvertReservationToSaleAsync(
        Order order, IBookRepository books, IStockMovementRepository movements,
        int? adminUserId, string note, CancellationToken ct)
    {
        foreach (var line in order.Lines)
        {
            await books.ConfirmSaleAsync(line.BookId, line.Quantity, ct);

            movements.Add(StockMovement.Create(
                line.BookId, -line.Quantity, StockMovementReason.Sale, note,
                orderId: order.Id, adminUserId: adminUserId));
        }
    }
}

// ---------- Bank transfer received ----------

public sealed record ConfirmBankTransferCommand(
    int OrderId, decimal AmountReceived, string? BankReference, bool AcceptShortfall = false)
    : ICommand<AdminOrderDetailsDto>, IAuditableCommand
{
    public string AuditEntityType => "Order";
    public string? AuditEntityId => OrderId.ToString();
    public string? AuditDetails =>
        $"Bank transfer received: {AmountReceived:0.00}; reference: {BankReference ?? "-"}" +
        (AcceptShortfall ? "; shortfall accepted" : "");
}

public sealed class ConfirmBankTransferCommandValidator : AbstractValidator<ConfirmBankTransferCommand>
{
    public ConfirmBankTransferCommandValidator()
    {
        RuleFor(x => x.OrderId).GreaterThan(0);
        RuleFor(x => x.AmountReceived).GreaterThan(0);
        RuleFor(x => x.BankReference).MaximumLength(100);
    }
}

public sealed class ConfirmBankTransferCommandHandler(
    IOrderRepository orderRepository,
    IBookRepository bookRepository,
    IStockMovementRepository stockMovementRepository,
    ICurrentActor currentActor,
    IUnitOfWork unitOfWork)
    : ICommandHandler<ConfirmBankTransferCommand, AdminOrderDetailsDto>
{
    public async Task<Result<AdminOrderDetailsDto>> Handle(ConfirmBankTransferCommand command, CancellationToken ct)
    {
        var order = await orderRepository.GetByIdAsync(command.OrderId, ct);
        if (order is null)
            return Result.Failure<AdminOrderDetailsDto>(OrderErrors.NotFound(command.OrderId));

        if (!order.CanReceiveTransfer)
            return Result.Failure<AdminOrderDetailsDto>(OrderErrors.InvalidStatus(order.Status, "confirm a bank transfer for"));

        if (command.AmountReceived < order.Total.Amount && !command.AcceptShortfall)
            return Result.Failure<AdminOrderDetailsDto>(ManualPaymentErrors.TransferAmountShort(
                command.AmountReceived, order.Total.Amount, order.Total.Currency));

        var reference = string.IsNullOrWhiteSpace(command.BankReference)
            ? $"transfer:{order.OrderNumber}"
            : $"transfer:{command.BankReference.Trim()}";

        await using var transaction = await unitOfWork.BeginTransactionAsync(ct);

        // Raises OrderPaidDomainEvent -> the usual confirmation email.
        order.ConfirmBankTransfer(reference);

        await ManualOrderStock.ConvertReservationToSaleAsync(
            order, bookRepository, stockMovementRepository, currentActor.AdminUserId,
            $"Order {order.OrderNumber}: bank transfer received", ct);

        await unitOfWork.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return Result.Success(order.ToAdminDetailsDto());
    }
}

// ---------- More time to pay ----------

public sealed record ExtendPaymentDeadlineCommand(int OrderId, int Hours)
    : ICommand<AdminOrderDetailsDto>, IAuditableCommand
{
    public string AuditEntityType => "Order";
    public string? AuditEntityId => OrderId.ToString();
    public string? AuditDetails => $"Payment deadline extended by {Hours}h";
}

public sealed class ExtendPaymentDeadlineCommandValidator : AbstractValidator<ExtendPaymentDeadlineCommand>
{
    public ExtendPaymentDeadlineCommandValidator()
    {
        RuleFor(x => x.OrderId).GreaterThan(0);
        RuleFor(x => x.Hours).InclusiveBetween(1, 168);
    }
}

public sealed class ExtendPaymentDeadlineCommandHandler(IOrderRepository orderRepository, IUnitOfWork unitOfWork)
    : ICommandHandler<ExtendPaymentDeadlineCommand, AdminOrderDetailsDto>
{
    public async Task<Result<AdminOrderDetailsDto>> Handle(ExtendPaymentDeadlineCommand command, CancellationToken ct)
    {
        var order = await orderRepository.GetByIdAsync(command.OrderId, ct);
        if (order is null)
            return Result.Failure<AdminOrderDetailsDto>(OrderErrors.NotFound(command.OrderId));

        if (!order.CanReceiveTransfer)
            return Result.Failure<AdminOrderDetailsDto>(OrderErrors.InvalidStatus(order.Status, "extend the payment deadline of"));

        order.ExtendPaymentDeadline(TimeSpan.FromHours(command.Hours), DateTimeOffset.UtcNow);

        await unitOfWork.SaveChangesAsync(ct);
        return Result.Success(order.ToAdminDetailsDto());
    }
}

// ---------- Cash on delivery confirmed by phone ----------

public sealed record ConfirmCashOnDeliveryCommand(int OrderId, string? Note)
    : ICommand<AdminOrderDetailsDto>, IAuditableCommand
{
    public string AuditEntityType => "Order";
    public string? AuditEntityId => OrderId.ToString();
    public string? AuditDetails => string.IsNullOrWhiteSpace(Note) ? "Cash on delivery confirmed" : $"Cash on delivery confirmed: {Note}";
}

public sealed class ConfirmCashOnDeliveryCommandValidator : AbstractValidator<ConfirmCashOnDeliveryCommand>
{
    public ConfirmCashOnDeliveryCommandValidator()
    {
        RuleFor(x => x.OrderId).GreaterThan(0);
        RuleFor(x => x.Note).MaximumLength(300);
    }
}

public sealed class ConfirmCashOnDeliveryCommandHandler(
    IOrderRepository orderRepository,
    IBookRepository bookRepository,
    IStockMovementRepository stockMovementRepository,
    ICurrentActor currentActor,
    IUnitOfWork unitOfWork)
    : ICommandHandler<ConfirmCashOnDeliveryCommand, AdminOrderDetailsDto>
{
    public async Task<Result<AdminOrderDetailsDto>> Handle(ConfirmCashOnDeliveryCommand command, CancellationToken ct)
    {
        var order = await orderRepository.GetByIdAsync(command.OrderId, ct);
        if (order is null)
            return Result.Failure<AdminOrderDetailsDto>(OrderErrors.NotFound(command.OrderId));

        if (!order.CanBeConfirmedForCashOnDelivery)
            return Result.Failure<AdminOrderDetailsDto>(OrderErrors.InvalidStatus(order.Status, "confirm"));

        await using var transaction = await unitOfWork.BeginTransactionAsync(ct);

        order.ConfirmCashOnDelivery();

        await ManualOrderStock.ConvertReservationToSaleAsync(
            order, bookRepository, stockMovementRepository, currentActor.AdminUserId,
            $"Order {order.OrderNumber}: cash on delivery confirmed", ct);

        await unitOfWork.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return Result.Success(order.ToAdminDetailsDto());
    }
}