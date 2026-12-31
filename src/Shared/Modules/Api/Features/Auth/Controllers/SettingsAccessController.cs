using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebAPI.Auth;

namespace WebAPI.Features.Auth.Controllers;

[ApiController]
[Route("api/auth/settings-access")]
[Authorize(Policy = AuthPolicies.Authenticated)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SettingsAccessController(IAuthorizationService authorization) : ControllerBase
{
    private static readonly (string Section, string[] AnyOf, string[] AllOf)[] Sections =
    [
        ("playlists", [EndpointIds.UserPlaylistsList], []),
        ("notes", [EndpointIds.UserNotesList], []),
        ("rules", [], [EndpointIds.MetadataList, EndpointIds.UserNotesList, EndpointIds.UserNotesUpsert]),
        ("config-sets", [EndpointIds.DownloadConfigSetsList], []),
        ("option-presets", [EndpointIds.OptionPresetsList], []),
        ("cookies", [EndpointIds.CookiesList], []),
        ("transfer", [EndpointIds.UserNotesList], []),
        ("notifications", [EndpointIds.NotificationsPreferencesGet, EndpointIds.NotificationsProvidersList], []),
        ("storage", [EndpointIds.StorageList], []),
        ("archive", [EndpointIds.Archive], []),
        ("access-control", [EndpointIds.AccessControlCatalog, EndpointIds.AccessControlPoliciesList], []),
        ("metadata", [EndpointIds.MetadataReindex, EndpointIds.MetadataDatabaseReindex, EndpointIds.MediaDelete, EndpointIds.MediaDeleteForStorageKey], []),
        ("import", [EndpointIds.ImportsSessionsCreate, EndpointIds.ImportsSessionsGet], []),
        ("stats", [EndpointIds.StatisticsOverview], []),
        ("viewing-insights", [EndpointIds.ViewingInsightsUsers], []),
        ("system", [EndpointIds.Diagnostics, EndpointIds.ApplicationReleases], []),
        ("workers", [EndpointIds.WorkersList], []),
        ("media-tools", [EndpointIds.MediaToolsUpdate], []),
        ("backups", [EndpointIds.BackupsList, EndpointIds.BackupsHealth, EndpointIds.BackupsJobsList], []),
        ("schedules", [EndpointIds.SchedulesList], [])
    ];

    [HttpGet]
    [EndpointSummary("List settings sections available to the current user")]
    [EndpointDescription("Evaluates the existing endpoint authorization policies for the settings menu. The returned sections describe navigation visibility.")]
    public async Task<ActionResult<SettingsAccessResponse>> Get()
    {
        var endpoints = Sections.SelectMany(section => section.AnyOf.Concat(section.AllOf)).Distinct();
        var decisions = await Task.WhenAll(endpoints.Select(async id =>
            (Id: id, Allowed: (await authorization.AuthorizeAsync(User, HttpContext, EndpointPolicy.PolicyName(id))).Succeeded)));
        var allowed = decisions.Where(decision => decision.Allowed).Select(decision => decision.Id).ToHashSet();
        var sections = Sections.Where(section => section.AllOf.All(allowed.Contains)
                && (section.AnyOf.Length == 0 || section.AnyOf.Any(allowed.Contains)))
            .Select(section => section.Section).ToArray();
        return Ok(new SettingsAccessResponse(sections));
    }
}

public sealed record SettingsAccessResponse(IReadOnlyList<string> Sections);
