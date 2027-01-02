using FrostStream.ApplicationContracts;
using Microsoft.AspNetCore.Mvc;
using Shared.Auth;
using Shared.Messaging;
using WebAPI.Auth;
using WebAPI.Features.Media;

namespace WebAPI.Features.Statistics.Controllers;

[ApiController]
[Route("api/global/statistics/pulse")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PulseController(
    IMessageBus bus, BrowserRoles roles, IMediaAccessChecker accessChecker,
    ILogger<PulseController> logger) : ControllerBase
{
    [HttpGet]
    [Endpoint(EndpointIds.StatisticsPulse)]
    [EndpointSummary("Get viewing statistics")]
    [EndpointDescription("Returns the caller's viewing statistics. Administrators may request a specific profile or combined statistics.")]
    public async Task<ActionResult<PulseStatistics>> Get(
        [FromQuery] int days = 30, [FromQuery] bool combined = false,
        [FromQuery] string? profile = null, CancellationToken ct = default)
    {
        var subject = AuthConstants.FindSubject(User);
        if (string.IsNullOrWhiteSpace(subject))
            return Unauthorized();

        var canManage = roles.CanManage(User);
        if ((combined || profile is not null) && !canManage)
            return StatusCode(403);
        if (days is not (30 or 90 or 365) || combined && profile is not null)
            return BadRequest("Choose a 30, 90, or 365 day range and one viewing scope.");

        var now = DateTimeOffset.UtcNow;
        var start = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero).AddDays(1 - days);
        var response = await SendAsync<PulseRequest, PulseResponse>(
            PulseRequest.Subject, new(combined ? null : profile ?? subject, start.ToUnixTimeSeconds(),
                now.ToUnixTimeSeconds(), canManage), ct);
        return response?.Statistics is { } statistics ? Ok(statistics) : StatusCode(503);
    }

    [HttpPost("/api/media/{mediaGuid:guid}/viewing-activity")]
    [Endpoint(EndpointIds.StatisticsRecordViewing)]
    [EndpointSummary("Record a viewing activity sample")]
    [EndpointDescription("Records measured playback and SponsorBlock time for the authenticated viewer.")]
    public async Task<IActionResult> Record(Guid mediaGuid, ViewingActivitySample sample, CancellationToken ct)
    {
        var subject = AuthConstants.FindSubject(User);
        if (string.IsNullOrWhiteSpace(subject))
            return Unauthorized();

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (sample.EventId == Guid.Empty || sample.SessionId == Guid.Empty ||
            sample.OccurredAt < now - 86400 || sample.OccurredAt > now + 60 ||
            !double.IsFinite(sample.WatchedSeconds) || sample.WatchedSeconds is < 0 or > 30 ||
            !double.IsFinite(sample.SponsorSeconds) || sample.SponsorSeconds is < 0 or > 86400 ||
            sample.WatchedSeconds + sample.SponsorSeconds <= 0 && !sample.Completed)
            return BadRequest("Invalid viewing activity sample.");

        var denied = await accessChecker.CheckWatchAccessAsync(User, mediaGuid, ct);
        if (denied is not null)
            return denied;

        var normalized = sample with { OccurredAt = Math.Min(now, sample.OccurredAt) };
        var response = await SendAsync<ViewingActivityRequest, ViewingActivityResponse>(
            ViewingActivityRequest.Subject, new(subject, mediaGuid, normalized), ct);
        return response?.Success == true ? NoContent() : StatusCode(503);
    }

    private async Task<TResponse?> SendAsync<TRequest, TResponse>(string topic, TRequest request, CancellationToken ct)
    {
        try
        {
            return await bus.RequestAsync<TRequest, TResponse>(topic, request, TimeSpan.FromSeconds(10), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Pulse request failed on {Topic}.", topic);
            return default;
        }
    }
}
