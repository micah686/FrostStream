using FrostStream.ApplicationContracts;
using Microsoft.AspNetCore.Mvc;
using Shared.Auth;
using Shared.Messaging;
using WebAPI.Auth;
using WebAPI.Features.Media;

namespace WebAPI.Features.PersonalLibrary;

[ApiController]
[Route("api/profile/library")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PersonalLibraryController(
    IMessageBus bus, IMediaAccessChecker accessChecker, ILogger<PersonalLibraryController> logger) : ControllerBase
{
    [HttpGet]
    [Endpoint(EndpointIds.PersonalLibraryRead)]
    [EndpointSummary("Read personal library settings")]
    [EndpointDescription("Returns the authenticated profile's pins, dismissals, bookmarks, followed channels, display names, and library rules.")]
    public Task<IActionResult> Read(CancellationToken ct) => Send(null, ct);

    [HttpPost]
    [Endpoint(EndpointIds.PersonalLibraryWrite)]
    [EndpointSummary("Update personal library settings")]
    [EndpointDescription("Applies up to 100 changes to the current profile's personal library without changing archived media.")]
    public async Task<IActionResult> Write(PersonalLibraryChange[] changes, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(AuthConstants.FindSubject(User)))
            return Unauthorized();
        if (changes.Length is < 1 or > 100)
            return BadRequest("Select between 1 and 100 changes.");

        var normalized = new List<PersonalLibraryChange>(changes.Length);
        foreach (var change in changes)
        {
            if (change?.Entry is not { } entry || !IsValid(entry, change.Remove))
                return BadRequest("Invalid personal library entry.");
            var id = entry.Kind is "follow" or "alias"
                ? long.Parse(entry.Id, System.Globalization.CultureInfo.InvariantCulture).ToString(System.Globalization.CultureInfo.InvariantCulture)
                : Guid.Parse(entry.Id).ToString();
            normalized.Add(change with
            {
                Entry = entry with
                {
                    Id = id, Name = entry.Name?.Trim(), Pattern = entry.Pattern?.Trim(),
                    CreatedAt = entry.Kind == "bookmark" && !change.Remove ? DateTimeOffset.UtcNow : null
                }
            });
        }

        if (normalized.Select(x => (x.Entry.Kind, x.Entry.Id)).Distinct().Count() != normalized.Count)
            return BadRequest("Each entry may be changed once per request.");

        var videos = normalized.Where(x => !x.Remove)
            .Select(x => x.Entry.Kind switch
            {
                "pin" or "dismiss" => Guid.Parse(x.Entry.Id),
                "bookmark" or "schedule" => x.Entry.MediaGuid!.Value,
                _ => Guid.Empty
            }).Where(id => id != Guid.Empty).Distinct();

        foreach (var batch in videos.Chunk(10))
        {
            var checks = await Task.WhenAll(batch.Select(video => accessChecker.CheckWatchAccessAsync(User, video, ct)));
            if (checks.FirstOrDefault(result => result is not null) is { } denied)
                return denied;
        }

        return await Send(normalized.ToArray(), ct);
    }

    private async Task<IActionResult> Send(PersonalLibraryChange[]? changes, CancellationToken ct)
    {
        var owner = AuthConstants.FindSubject(User);
        if (string.IsNullOrWhiteSpace(owner))
            return Unauthorized();

        PersonalLibraryResponse? result;
        try
        {
            result = await bus.RequestAsync<PersonalLibraryRequest, PersonalLibraryResponse>(
                PersonalLibraryRequest.Subject, new(owner, changes), TimeSpan.FromSeconds(15), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Could not reach the personal library service.");
            result = null;
        }
        if (result is null)
            return StatusCode(503, "The personal library service is unavailable.");
        if (result.Error is not null)
            return StatusCode(result.Status, result.Error);
        return changes is null ? Ok(result.Entries) : NoContent();
    }

    private static bool IsValid(PersonalLibraryEntry entry, bool remove)
    {
        var validId = entry.Kind switch
        {
            "follow" or "alias" => long.TryParse(entry.Id, out var id) && id > 0,
            "pin" or "dismiss" or "bookmark" or "visibility" or "playlist" or "schedule" =>
                Guid.TryParse(entry.Id, out var guid) && guid != Guid.Empty,
            _ => false
        };
        if (!validId || entry.Name?.Length > 120 || entry.Pattern?.Length > 120 ||
            entry.Field?.Length > 20 || entry.Color?.Length > 7 || entry.Icon?.Length > 20)
            return false;
        if (remove)
            return true;

        var validRule = entry.Field is "title" or "creator" or "handle" or "platform" &&
            !string.IsNullOrWhiteSpace(entry.Pattern);
        return entry.Kind switch
        {
            "alias" => !string.IsNullOrWhiteSpace(entry.Name),
            "bookmark" => !string.IsNullOrWhiteSpace(entry.Name) && entry.MediaGuid is { } media &&
                media != Guid.Empty && entry.Seconds is >= 0 and <= int.MaxValue,
            "schedule" => entry.MediaGuid is { } target && target != Guid.Empty &&
                entry.ScheduledFor is { } due && due > DateTimeOffset.UtcNow.ToUnixTimeSeconds() && due <= 253402300799L,
            "visibility" => validRule,
            "playlist" => (entry.Field is null && entry.Pattern is null || validRule) &&
                entry.Icon is "list" or "star" or "music" or "film" or "heart" &&
                entry.Color is { Length: 7 } color && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit),
            _ => true
        };
    }
}
