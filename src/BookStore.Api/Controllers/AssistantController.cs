using System.Security.Claims;
using BookStore.Api.Common;
using BookStore.Application.Assistant.Commands;
using BookStore.Application.Assistant.Queries;
using BookStore.Infrastructure.Auth;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.JsonWebTokens;

namespace BookStore.Api.Controllers;

public sealed record AssistantMessageRequest(Guid? ConversationId, string Message, string? Language, int? ContextBookId);

/// «اسأل أفندي». Anonymous; a valid customer token personalises answers and
/// ties the conversation to the account.
[ApiController]
[Route("api/assistant")]
public sealed class AssistantController(ISender sender) : ControllerBase
{
    [HttpGet("status")]
    [ProducesResponseType(typeof(AssistantStatusDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Status(CancellationToken ct) =>
        (await sender.Send(new GetAssistantStatusQuery(), ct)).ToActionResult();

    [HttpPost("messages")]
    [EnableRateLimiting("assistant")]
    [ProducesResponseType(typeof(AssistantReplyDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Send(AssistantMessageRequest request, CancellationToken ct) =>
        (await sender.Send(new SendAssistantMessageCommand(
            request.ConversationId, request.Message, request.Language, request.ContextBookId,
            await OptionalCustomerIdAsync(), HttpContext.Connection.RemoteIpAddress?.ToString()), ct))
        .ToActionResult();

    [HttpGet("conversations/{id:guid}")]
    [ProducesResponseType(typeof(AssistantConversationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Conversation(Guid id, CancellationToken ct) =>
        (await sender.Send(new GetAssistantConversationQuery(id, await OptionalCustomerIdAsync()), ct)).ToActionResult();

    private async Task<int?> OptionalCustomerIdAsync()
    {
        var auth = await HttpContext.AuthenticateAsync(CustomerTokenGenerator.CustomerScheme);
        return auth.Succeeded ? int.Parse(auth.Principal.FindFirstValue(JwtRegisteredClaimNames.Sub)!) : null;
    }
}