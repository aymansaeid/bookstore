using BookStore.Api.Common;
using BookStore.Application.Currencies;
using BookStore.Domain.Users;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookStore.Api.Controllers;

public sealed record SetExchangeMarginRequest(decimal MarginPercent);

public sealed record PinExchangeRateRequest(decimal TryPerUsd);

/// USD/TRY: the central bank's rate, the shop's margin, and a rate pinned by hand.
[Authorize(Roles = nameof(AdminRole.Admin))]
[ApiController]
[Route("api/admin/currency")]
public sealed class AdminCurrencyController(ISender sender) : ControllerBase
{
    /// Today's bank rate, the margin, the rate customers see, an example, the last 30 bulletins.
    [HttpGet]
    [ProducesResponseType(typeof(ExchangeRateStatusDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Status(CancellationToken ct) =>
        (await sender.Send(new GetExchangeRateStatusQuery(), ct)).ToActionResult();

    /// Ask the central bank now instead of waiting for the hourly run.
    [HttpPost("refresh")]
    [ProducesResponseType(typeof(ExchangeRateRefreshResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Refresh(CancellationToken ct) =>
        (await sender.Send(new RefreshExchangeRateCommand(), ct)).ToActionResult();

    /// 0–20 %, added to the bank's rate.
    [HttpPut("margin")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SetMargin(SetExchangeMarginRequest r, CancellationToken ct) =>
        (await sender.Send(new SetExchangeMarginCommand(r.MarginPercent), ct)).ToActionResult();

    /// Use this rate as is (no margin) until unpinned.
    [HttpPut("pin")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Pin(PinExchangeRateRequest r, CancellationToken ct) =>
        (await sender.Send(new PinExchangeRateCommand(r.TryPerUsd), ct)).ToActionResult();

    /// Back to the bank's rate plus the margin.
    [HttpDelete("pin")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Unpin(CancellationToken ct) =>
        (await sender.Send(new UnpinExchangeRateCommand(), ct)).ToActionResult();
}
