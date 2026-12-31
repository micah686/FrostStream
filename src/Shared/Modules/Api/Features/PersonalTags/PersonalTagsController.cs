using FrostStream.ApplicationContracts;
using Microsoft.AspNetCore.Mvc;
using Shared.Auth;
using Shared.Messaging;
using WebAPI.Auth;
using WebAPI.Features.Media;

namespace WebAPI.Features.PersonalTags;

[ApiController]
[Route("api/profile/tags")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PersonalTagsController(
    IMessageBus bus, IMediaAccessChecker accessChecker, ILogger<PersonalTagsController> logger) : ControllerBase
{
    [HttpGet]
    [Endpoint(EndpointIds.PersonalTagsList)]
    [EndpointSummary("List personal tags and rules")]
    [EndpointDescription("Returns the authenticated profile's tags and automatic tagging rules, including each tag's name and color.")]
    public Task<IActionResult> List(CancellationToken ct) => Send(new("", PersonalTagOperation.List), ct);

    [HttpPost]
    [Endpoint(EndpointIds.PersonalTagsSave)]
    [EndpointSummary("Create or update a personal tag")]
    [EndpointDescription("Creates or updates a tag owned by the authenticated profile. A newly created tag can also be assigned to the supplied videos and channels.")]
    public Task<IActionResult> Save(TagInput input, CancellationToken ct) =>
        Send(new("", PersonalTagOperation.SaveTag, Id: input.Id, Name: input.Name, Color: input.Color,
            Videos: input.Videos, Channels: input.Channels), ct);

    [HttpDelete("{id}")]
    [Endpoint(EndpointIds.PersonalTagsDelete)]
    [EndpointSummary("Delete a personal tag")]
    [EndpointDescription("Deletes a tag owned by the authenticated profile along with its manual assignments and associated automatic rules.")]
    public Task<IActionResult> Delete(string id, CancellationToken ct) => Send(new("", PersonalTagOperation.DeleteTag, Id: id), ct);

    [HttpPost("rules")]
    [Endpoint(EndpointIds.PersonalTagsRuleSave)]
    [EndpointSummary("Create or update a personal tagging rule")]
    [EndpointDescription("Creates or updates a profile-owned rule that applies a tag to videos whose selected metadata field contains the supplied text.")]
    public Task<IActionResult> SaveRule(RuleInput input, CancellationToken ct) =>
        Send(new("", PersonalTagOperation.SaveRule, Id: input.Id, TagId: input.TagId, Field: input.Field, Pattern: input.Pattern), ct);

    [HttpDelete("rules/{id}")]
    [Endpoint(EndpointIds.PersonalTagsRuleDelete)]
    [EndpointSummary("Delete a personal tagging rule")]
    [EndpointDescription("Deletes an automatic tagging rule owned by the authenticated profile. Other rules and manual assignments remain available.")]
    public Task<IActionResult> DeleteRule(string id, CancellationToken ct) => Send(new("", PersonalTagOperation.DeleteRule, Id: id), ct);

    [HttpGet("videos/{mediaGuid:guid}")]
    [Endpoint(EndpointIds.PersonalTagsVideo)]
    [EndpointSummary("Get personal tags for a video")]
    [EndpointDescription("Returns the authenticated profile's tags applied to the video, identifying manual, inherited channel, and automatic rule sources. Requires watch access.")]
    public Task<IActionResult> Video(Guid mediaGuid, CancellationToken ct) =>
        Send(new("", PersonalTagOperation.ReadTarget, Videos: [mediaGuid]), ct);

    [HttpGet("channels/{accountId:long:min(1)}")]
    [Endpoint(EndpointIds.PersonalTagsChannel)]
    [EndpointSummary("Get personal tags for a channel")]
    [EndpointDescription("Returns the authenticated profile's manual tag assignments for the requested channel. These tags are also inherited by the channel's videos.")]
    public Task<IActionResult> Channel(long accountId, CancellationToken ct) =>
        Send(new("", PersonalTagOperation.ReadTarget, Channels: [accountId]), ct);

    [HttpPost("assignments")]
    [Endpoint(EndpointIds.PersonalTagsAssign)]
    [EndpointSummary("Bulk update personal tag assignments")]
    [EndpointDescription("Adds or removes a profile-owned tag on up to 100 videos and channels in one operation. Video targets require watch access.")]
    public Task<IActionResult> Assign(AssignmentInput input, CancellationToken ct) =>
        Send(new("", PersonalTagOperation.Assign, TagId: input.TagId, Videos: input.Videos, Channels: input.Channels, Add: input.Add), ct);

    private async Task<IActionResult> Send(PersonalTagRequest request, CancellationToken ct)
    {
        var owner = AuthConstants.FindSubject(User);
        if (string.IsNullOrWhiteSpace(owner))
            return Unauthorized();

        var videos = request.Videos ?? [];
        if (videos.Length + (request.Channels?.Length ?? 0) > 100)
            return BadRequest("Select at most 100 items.");
        if (videos.Contains(Guid.Empty))
            return BadRequest("Select a valid video.");

        foreach (var batch in videos.Distinct().Chunk(10))
        {
            var checks = await Task.WhenAll(batch.Select(video => accessChecker.CheckWatchAccessAsync(User, video, ct)));
            if (checks.FirstOrDefault(result => result is not null) is { } denied)
                return denied;
        }

        PersonalTagResponse? response;
        try
        {
            response = await bus.RequestAsync<PersonalTagRequest, PersonalTagResponse>(
                PersonalTagRequest.Subject, request with { Owner = owner }, TimeSpan.FromSeconds(10), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Could not reach the personal tag service.");
            response = null;
        }

        if (response is null)
            return StatusCode(503, "The personal tag service is unavailable.");
        return response.Error is null ? Ok(response) : StatusCode(response.Status, response.Error);
    }

    public sealed record TagInput(string? Id, string Name, string Color, Guid[]? Videos, long[]? Channels);
    public sealed record RuleInput(string? Id, string TagId, string Field, string Pattern);
    public sealed record AssignmentInput(string TagId, Guid[]? Videos, long[]? Channels, bool Add);
}
