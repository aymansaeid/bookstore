using BookStore.Api.Common;
using BookStore.Application.Books.MachineTranslation;
using BookStore.Application.Books.Translations;
using BookStore.Application.Common;
using BookStore.Domain.Users;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace BookStore.Api.Controllers;

public sealed record QueueBookTranslationsRequest(IReadOnlyList<int>? BookIds, IReadOnlyList<string>? Languages, bool Overwrite);

public sealed record ApplyReadyTranslationsRequest(int? Max);

/// Body of "apply": leave it out (or send null) to apply the machine text as is.
public sealed record ApplyTranslationDraftRequest(
    string Title, string? Subtitle, string? Author, string? Description, string? EditionLabel,
    IReadOnlyList<string>? Highlights);

/// Machine translation of book texts by Claude. Nothing reaches the shop
/// until the admin saves a suggestion or applies a draft.
[Authorize(Roles = nameof(AdminRole.Admin))]
[ApiController]
[Route("api/admin/translations")]
public sealed class AdminTranslationsController(ISender sender) : ControllerBase
{
    /// Budget, queue counts and how many books still miss en / tr.
    [HttpGet("summary")]
    [ProducesResponseType(typeof(MachineTranslationSummaryDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Summary(CancellationToken ct) =>
        (await sender.Send(new GetMachineTranslationSummaryQuery(), ct)).ToActionResult();

    /// Translate one book now and return the text for the form. Saves nothing on the book.
    [HttpPost("books/{bookId:int}/{lang}/suggest")]
    [ProducesResponseType(typeof(BookTranslationSuggestionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Suggest(int bookId, string lang, CancellationToken ct) =>
        (await sender.Send(new SuggestBookTranslationCommand(bookId, lang), ct)).ToActionResult();

    /// Queue books for background translation. Empty body = every active book, en and tr, missing only.
    [HttpPost("books/queue")]
    [ProducesResponseType(typeof(QueueBookTranslationsResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Queue([FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] QueueBookTranslationsRequest? r, CancellationToken ct) =>
        (await sender.Send(new QueueBookTranslationsCommand(r?.BookIds, r?.Languages, r?.Overwrite ?? false), ct))
            .ToActionResult();

    /// status: Pending | Ready | Failed | Applied | Discarded. lang: en | tr.
    [HttpGet("drafts")]
    [ProducesResponseType(typeof(PagedResult<BookTranslationDraftDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Drafts(
        [FromQuery] string? status, [FromQuery] string? lang, [FromQuery] int? bookId,
        CancellationToken ct, [FromQuery] int page = 1, [FromQuery] int pageSize = 20) =>
        (await sender.Send(new GetBookTranslationDraftsQuery(status, lang, bookId, page, pageSize), ct)).ToActionResult();

    /// Copy a Ready draft onto the book, optionally with the admin's corrections.
    [HttpPost("drafts/{id:int}/apply")]
    [ProducesResponseType(typeof(BookTranslationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Apply(int id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ApplyTranslationDraftRequest? r, CancellationToken ct)
    {
        var edit = r is null
            ? null
            : new BookTranslationEdit(r.Title, r.Subtitle, r.Author, r.Description, r.EditionLabel, r.Highlights);

        return (await sender.Send(new ApplyBookTranslationDraftCommand(id, edit), ct)).ToActionResult();
    }

    /// Apply every Ready draft whose book still lacks that language (or was queued with overwrite).
    [HttpPost("drafts/apply-ready")]
    [ProducesResponseType(typeof(ApplyReadyBookTranslationsResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ApplyReady([FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ApplyReadyTranslationsRequest? r, CancellationToken ct) =>
        (await sender.Send(new ApplyReadyBookTranslationsCommand(r?.Max), ct)).ToActionResult();

    [HttpPost("drafts/{id:int}/discard")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Discard(int id, CancellationToken ct) =>
        (await sender.Send(new DiscardBookTranslationDraftCommand(id), ct)).ToActionResult();

    /// Failed → queue again. Ready → translate again.
    [HttpPost("drafts/{id:int}/retry")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Retry(int id, CancellationToken ct) =>
        (await sender.Send(new RetryBookTranslationDraftCommand(id), ct)).ToActionResult();
}
