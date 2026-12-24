using BookStore.Api.Common;
using BookStore.Application.Assistant.Queries;
using BookStore.Domain.Users;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookStore.Api.Controllers;

[Authorize(Roles = nameof(AdminRole.Admin))]
[ApiController]
[Route("api/admin/assistant")]
public sealed class AdminAssistantController(ISender sender) : ControllerBase
{
    /// Spend and token use for a month (default: this month, UTC).
    [HttpGet("usage")]
    [ProducesResponseType(typeof(AssistantUsageDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Usage([FromQuery] int? year, [FromQuery] int? month, CancellationToken ct) =>
        (await sender.Send(new GetAssistantUsageQuery(year, month), ct)).ToActionResult();
}