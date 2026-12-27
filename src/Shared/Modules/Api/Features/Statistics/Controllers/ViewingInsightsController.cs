using FrostStream.ApplicationContracts;
using Microsoft.AspNetCore.Mvc;
using Shared.Auth;
using Shared.Messaging;
using WebAPI.Auth;
using WebAPI.Features.Media;

namespace WebAPI.Features.Statistics.Controllers;

[ApiController]
[Route("api/viewing-insights")]
public sealed class ViewingInsightsController(
    IMessageBus bus,
    IMediaAccessChecker accessChecker,
    ILogger<ViewingInsightsController> logger) : ControllerBase
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    [HttpPost("/api/media/{mediaGuid:guid}/viewing-activity")]
    [Endpoint(EndpointIds.ViewingActivityRecord)]
    [EndpointSummary("Record playback activity for the current user")]
    [EndpointDescription("Checks media access and records playback time against the profile identified by the current session.")]
    public async Task<IActionResult> Record(Guid mediaGuid, ViewingActivityBody body, CancellationToken ct)
    {
        var owner = AuthConstants.FindSubject(User);
        if (string.IsNullOrWhiteSpace(owner))
            return Unauthorized();
        if (await accessChecker.CheckWatchAccessAsync(User, mediaGuid, ct) is { } denied)
            return denied;

        var response = await SendAsync<ViewingActivityRequest, ViewingActivityResponse>(ViewingInsightsSubjects.Record,
            new ViewingActivityRequest(owner, mediaGuid, body.SessionId, body.Minutes), ct);
        if (response?.Invalid == true)
            return BadRequest("Invalid playback activity.");
        return response?.Success == true ? NoContent() : Unavailable();
    }

    [HttpGet]
    [Endpoint(EndpointIds.ViewingInsightsPersonal)]
    [EndpointSummary("Get the current user's viewing insights")]
    [EndpointDescription("Returns viewing activity for the authenticated profile over the requested time range and time zone.")]
    public Task<IActionResult> Personal([FromQuery] int days = 30, [FromQuery] string timeZone = "UTC", CancellationToken ct = default)
    {
        var owner = AuthConstants.FindSubject(User);
        return string.IsNullOrWhiteSpace(owner)
            ? Task.FromResult<IActionResult>(Unauthorized())
            : GetAsync(new ViewingInsightsRequest(owner, days, timeZone, IncludeUsers: false), ct);
    }

    [HttpGet("users")]
    [Endpoint(EndpointIds.ViewingInsightsUsers)]
    [EndpointSummary("Get combined or individual viewing insights across users")]
    [EndpointDescription("Returns combined or individual profile activity for callers with permission to review viewing insights across users.")]
    public Task<IActionResult> Users([FromQuery] string? subject, [FromQuery] int days = 30,
        [FromQuery] string timeZone = "UTC", CancellationToken ct = default)
    {
        return string.IsNullOrWhiteSpace(AuthConstants.FindSubject(User))
            ? Task.FromResult<IActionResult>(Unauthorized())
            : GetAsync(new ViewingInsightsRequest(subject, days, timeZone, IncludeUsers: true), ct);
    }

    private async Task<IActionResult> GetAsync(ViewingInsightsRequest request, CancellationToken ct)
    {
        var response = await SendAsync<ViewingInsightsRequest, ViewingInsightsResponse>(ViewingInsightsSubjects.Get, request, ct);
        if (response?.Invalid == true)
            return BadRequest("Choose a supported time zone and a range of 1 to 90 days.");
        return response?.Insights is { } insights ? Ok(insights) : Unavailable();
    }

    private async Task<TResponse?> SendAsync<TRequest, TResponse>(string subject, TRequest request, CancellationToken ct)
        where TRequest : class where TResponse : class
    {
        try
        {
            return await bus.RequestAsync<TRequest, TResponse>(subject, request, Timeout, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Viewing insights request failed on {Subject}.", subject);
            return null;
        }
    }

    private ObjectResult Unavailable() => StatusCode(StatusCodes.Status503ServiceUnavailable, "Viewing insights are unavailable.");
}

public sealed record ViewingActivityBody(Guid SessionId, ViewingMinute[] Minutes);
