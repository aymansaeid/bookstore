using BookStore.Api.Common;
using BookStore.Application.Common;
using BookStore.Application.Legal;
using BookStore.Application.Legal.Queries;
using BookStore.Application.Orders;
using BookStore.Application.Orders.Commands;
using BookStore.Application.Orders.Queries;
using BookStore.Domain.Orders;
using BookStore.Domain.Users;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace BookStore.Api.Controllers;

public sealed record ShipOrderRequest(string Carrier, string TrackingNumber);
public sealed record CancelOrderRequest(string Reason);

public sealed record ConfirmTransferRequest(decimal AmountReceived, string? BankReference, bool AcceptShortfall = false);
public sealed record ExtendPaymentRequest(int Hours);
public sealed record ConfirmCodRequest(string? Note);

[Authorize(Roles = nameof(AdminRole.Admin))]
[ApiController]
[Route("api/admin/orders")]
public sealed class AdminOrdersController(ISender sender) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<AdminOrderSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(
        [FromQuery] OrderStatus? status,
        [FromQuery] string? search,
        CancellationToken ct,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20) =>
        (await sender.Send(new ListOrdersQuery(status, search, page, pageSize), ct)).ToActionResult();

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(AdminOrderDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(int id, CancellationToken ct) =>
        (await sender.Send(new GetAdminOrderByIdQuery(id), ct)).ToActionResult();

    [HttpPost("{id:int}/ship")]
    [ProducesResponseType(typeof(AdminOrderDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Ship(int id, ShipOrderRequest request, CancellationToken ct) =>
        (await sender.Send(new ShipOrderCommand(id, request.Carrier, request.TrackingNumber), ct)).ToActionResult();

    [HttpPut("{id:int}/tracking")]
    [ProducesResponseType(typeof(AdminOrderDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CorrectTracking(int id, ShipOrderRequest request, CancellationToken ct) =>
        (await sender.Send(new CorrectTrackingInfoCommand(id, request.Carrier, request.TrackingNumber), ct))
        .ToActionResult();

    [HttpPost("{id:int}/deliver")]
    [ProducesResponseType(typeof(AdminOrderDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Deliver(int id, CancellationToken ct) =>
        (await sender.Send(new MarkOrderDeliveredCommand(id), ct)).ToActionResult();

    [HttpPost("{id:int}/cancel")]
    [ProducesResponseType(typeof(AdminOrderDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(int id, CancelOrderRequest request, CancellationToken ct) =>
        (await sender.Send(new CancelOrderCommand(id, request.Reason), ct)).ToActionResult();

    [HttpGet("{id:int}/documents")]
    [ProducesResponseType(typeof(IReadOnlyList<OrderLegalRecordDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Documents(int id, CancellationToken ct) =>
    (await sender.Send(new GetAdminOrderLegalRecordsQuery(id), ct)).ToActionResult();

    /// The transfer arrived: Paid, stock sold, confirmation email.
    [HttpPost("{id:int}/confirm-transfer")]
    [ProducesResponseType(typeof(AdminOrderDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ConfirmTransfer(int id, ConfirmTransferRequest request, CancellationToken ct) =>
        (await sender.Send(new ConfirmBankTransferCommand(
            id, request.AmountReceived, request.BankReference, request.AcceptShortfall), ct)).ToActionResult();

    [HttpPost("{id:int}/extend-payment")]
    [ProducesResponseType(typeof(AdminOrderDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ExtendPayment(int id, ExtendPaymentRequest request, CancellationToken ct) =>
        (await sender.Send(new ExtendPaymentDeadlineCommand(id, request.Hours), ct)).ToActionResult();

    /// Cash on delivery confirmed with the customer: stock sold, ready to ship.
    [HttpPost("{id:int}/confirm-cod")]
    [ProducesResponseType(typeof(AdminOrderDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ConfirmCod(
        int id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ConfirmCodRequest? request, CancellationToken ct) =>
        (await sender.Send(new ConfirmCashOnDeliveryCommand(id, request?.Note), ct)).ToActionResult();
}