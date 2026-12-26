using FrostStream.ApplicationContracts;
using Microsoft.AspNetCore.Mvc;
using Shared.Messaging;
using WebAPI.Auth;
using WebAPI.Features.Common;

namespace WebAPI.Features.CreatorMonitor.Controllers;

[ApiController]
[Route("api/archive")]
public sealed class ArchiveController(IMessageBus bus) : ControllerBase
{
    [HttpPost]
    [Endpoint(EndpointIds.Archive)]
    [EndpointSummary("Manage archival policies")]
    [EndpointDescription("Preview and configure source rules, library thresholds, removal suppression, retention and subtitle retrieval.")]
    public async Task<ActionResult<ArchiveResponse>> Manage(ArchiveRequest request, CancellationToken ct)
    {
        if (request.Action == "fetch" && !YtDlpSourceUrlValidator.TryValidate(request.Key, out var error))
            return BadRequest(new ArchiveResponse(error));
        var response = await bus.RequestAsync<ArchiveRequest, ArchiveResponse>(
            "archive.manage", request, TimeSpan.FromMinutes(3), ct);
        if (response == null) return StatusCode(503);
        return response.Error == null ? Ok(response) : BadRequest(response);
    }
}
