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
    public Task<IActionResult> List(CancellationToken ct) => Send(new("", PersonalTagOperation.List), ct);

    [HttpPost]
    [Endpoint(EndpointIds.PersonalTagsSave)]
    public Task<IActionResult> Save(TagInput input, CancellationToken ct) =>
        Send(new("", PersonalTagOperation.SaveTag, Id: input.Id, Name: input.Name, Color: input.Color,
            Videos: input.Videos, Channels: input.Channels), ct);

    [HttpDelete("{id}")]
    [Endpoint(EndpointIds.PersonalTagsDelete)]
    public Task<IActionResult> Delete(string id, CancellationToken ct) => Send(new("", PersonalTagOperation.DeleteTag, Id: id), ct);

    [HttpPost("rules")]
    [Endpoint(EndpointIds.PersonalTagsRuleSave)]
    public Task<IActionResult> SaveRule(RuleInput input, CancellationToken ct) =>
        Send(new("", PersonalTagOperation.SaveRule, Id: input.Id, TagId: input.TagId, Field: input.Field, Pattern: input.Pattern), ct);

    [HttpDelete("rules/{id}")]
    [Endpoint(EndpointIds.PersonalTagsRuleDelete)]
    public Task<IActionResult> DeleteRule(string id, CancellationToken ct) => Send(new("", PersonalTagOperation.DeleteRule, Id: id), ct);

    [HttpGet("videos/{mediaGuid:guid}")]
    [Endpoint(EndpointIds.PersonalTagsVideo)]
    public Task<IActionResult> Video(Guid mediaGuid, CancellationToken ct) =>
        Send(new("", PersonalTagOperation.ReadTarget, Videos: [mediaGuid]), ct);

    [HttpGet("channels/{accountId:long:min(1)}")]
    [Endpoint(EndpointIds.PersonalTagsChannel)]
    public Task<IActionResult> Channel(long accountId, CancellationToken ct) =>
        Send(new("", PersonalTagOperation.ReadTarget, Channels: [accountId]), ct);

    [HttpPost("assignments")]
    [Endpoint(EndpointIds.PersonalTagsAssign)]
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
