using System.Security.Cryptography;
using FrostStream.ApplicationContracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Shared.Auth;
using Shared.Messaging;
using Shared.Storage;
using WebAPI.Auth;
using WebAPI.Features.Media;

namespace WebAPI.Features.Household;

public sealed class HouseholdClient(IMessageBus bus, IDataProtectionProvider provider)
{
    private readonly ITimeLimitedDataProtector tickets = provider.CreateProtector("Household.v1").ToTimeLimitedDataProtector();
    public Task<SocialResult?> Send(SocialCommand command, CancellationToken ct) =>
        bus.RequestAsync<SocialCommand, SocialResult>("household.command", command, TimeSpan.FromSeconds(10), ct);

    public void Issue(HttpContext context, string name, string value, int minutes)
    {
        var lifetime = TimeSpan.FromMinutes(minutes);
        context.Response.Cookies.Append(name, tickets.Protect(name + ":" + value, lifetime), new CookieOptions
        {
            HttpOnly = true, Secure = context.Request.IsHttps, SameSite = SameSiteMode.Strict,
            MaxAge = lifetime, Path = "/api"
        });
    }

    public string? Ticket(HttpContext context, string name)
    {
        if (context.Request.Cookies[name] is not { } cookie) return null;
        try
        {
            var value = tickets.Unprotect(cookie);
            return value.StartsWith(name + ":", StringComparison.Ordinal) ? value[(name.Length + 1)..] : null;
        }
        catch (CryptographicException) { return null; }
    }

    public string? Unlock(HttpContext context, string subject)
    {
        var value = Ticket(context, "fs_household");
        return value?.StartsWith(subject + ":", StringComparison.Ordinal) == true ? value[(subject.Length + 1)..] : null;
    }
}

[ApiController]
[Route("api/household")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class HouseholdController(HouseholdClient client, IMediaAccessChecker access,
    IMessageBus bus, IStoreProvider storage, ILogger<HouseholdController> logger) : ControllerBase
{
    private readonly PasswordHasher<string> passwords = new();

    private IActionResult Respond(SocialResult? result) => result switch
    {
        null => StatusCode(503),
        { Error: not null } => BadRequest(new { result.Error }),
        _ => Ok(result with { Verifier = null, Version = null })
    };

    [HttpGet("me")]
    [Authorize(Policy = AuthPolicies.Authenticated)]
    [EndpointSummary("Read household preferences")]
    [EndpointDescription("Returns the current account's language, restrictions, active viewing allowance and device lock state.")]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        if (AuthConstants.FindSubject(User) is not { } subject) return Unauthorized();
        return Respond(await client.Send(new(subject, new("me"), UnlockVersion: client.Unlock(HttpContext, subject)), ct));
    }

    [HttpPost("unlock")]
    [Authorize(Policy = AuthPolicies.Authenticated)]
    [EnableRateLimiting("household-secrets")]
    [EndpointSummary("Temporarily unlock household settings")]
    [EndpointDescription("Verifies the household PIN and grants a short device session without elevating account permissions.")]
    public async Task<IActionResult> Unlock(SocialInput input, CancellationToken ct)
    {
        if (AuthConstants.FindSubject(User) is not { } subject) return Unauthorized();
        var result = await client.Send(new(subject, new("verify")), ct);
        if (result?.Verifier == null || input.Text is not { Length: >= 6 and <= 12 } ||
            passwords.VerifyHashedPassword("pin", result.Verifier, input.Text) == PasswordVerificationResult.Failed)
            return BadRequest(new { error = "Incorrect PIN." });
        client.Issue(HttpContext, "fs_household", subject + ":" + result.Version, 5);
        return Ok(new { unlocked = true });
    }

    [HttpPost("language")]
    [Authorize(Policy = AuthPolicies.Authenticated)]
    [EndpointSummary("Save an interface language")]
    [EndpointDescription("Stores the current user's interface language independently of the browser and other household accounts.")]
    public async Task<IActionResult> Language(SocialInput input, CancellationToken ct)
    {
        if (AuthConstants.FindSubject(User) is not { } subject) return Unauthorized();
        return Respond(await client.Send(new(subject, new("language", Text: input.Text),
            UnlockVersion: client.Unlock(HttpContext, subject)), ct));
    }

    [HttpPost]
    [Endpoint(EndpointIds.Social)]
    [EndpointSummary("Use household and Watch Together features")]
    [EndpointDescription("Manages personal language, recommendations, viewing sessions, extension requests and authorized synchronized playback rooms.")]
    public async Task<IActionResult> Social(SocialInput input, CancellationToken ct)
    {
        if (AuthConstants.FindSubject(User) is not { } subject) return Unauthorized();
        if (input.Action is not ("request" or "inbox" or "dismiss"))
        {
            if (input.Action is not ("pulse" or "create" or "sync" or "chat" or "control" or "close" or "recommend")
                || input.Media == Guid.Empty) return BadRequest();
            if (await access.CheckWatchAccessAsync(User, input.Media, ct) is { } denied) return denied;
        }
        var result = await client.Send(new(subject, input, UnlockVersion: client.Unlock(HttpContext, subject)), ct);
        if (result?.Inbox != null)
        {
            var visible = new List<Suggestion>();
            foreach (var item in result.Inbox)
                if (await access.CheckWatchAccessAsync(User, item.Media, ct) == null) visible.Add(item);
            result = result with { Inbox = visible.ToArray() };
        }
        return Respond(result);
    }

    [HttpPost("manage")]
    [Endpoint(EndpointIds.Household)]
    [EndpointSummary("Manage household profiles and public links")]
    [EndpointDescription("Restricts existing accounts, reviews active sessions, approves extra time and manages expiring read-only public shares.")]
    public async Task<IActionResult> Manage(SocialInput input, CancellationToken ct)
    {
        if (AuthConstants.FindSubject(User) is not { } subject) return Unauthorized();
        if (input.Action is not ("panel" or "settings" or "pin" or "profile" or "approve" or "decline" or "share" or "revoke"))
            return BadRequest();
        string? verifier = null;
        if (input.Action == "pin")
        {
            if (input.Enabled && (input.Text is not { Length: >= 6 and <= 12 } || !input.Text.All(char.IsAsciiDigit)))
                return BadRequest(new { error = "Use 6–12 digits." });
            if (input.Enabled) verifier = passwords.HashPassword("pin", input.Text!);
            input = input with { Text = null };
        }
        if (input.Action == "share")
        {
            if (!string.IsNullOrEmpty(input.Code))
            {
                if (input.Code.Length is < 8 or > 128) return BadRequest(new { error = "Use 8–128 password characters." });
                verifier = passwords.HashPassword("share", input.Code);
            }
            input = input with { Approved = null, Code = null };
        }
        var command = new SocialCommand(subject, input, true, client.Unlock(HttpContext, subject), verifier);
        var result = await client.Send(command, ct);
        if (input.Action == "share" && result?.Items is { } items)
        {
            foreach (var media in items)
            {
                if (await access.CheckWatchAccessAsync(User, media, ct) is { } denied) return denied;
                if (await Resolve(media, ct) == null) return NotFound();
            }
            result = await client.Send(command with { Input = input with { Approved = items } }, ct);
        }
        return Respond(result);
    }

    [AllowAnonymous]
    [HttpGet("open")]
    [EnableRateLimiting("household-secrets")]
    [EndpointSummary("Open a public media link")]
    [EndpointDescription("Checks a bearer link and optional password, issuing a browser ticket scoped to that single share for one hour.")]
    public async Task<IActionResult> Open(CancellationToken ct)
    {
        var secret = Request.Headers["X-Share"].ToString();
        var password = Uri.UnescapeDataString(Request.Headers["X-Password"].ToString());
        if (secret.Length != 64 || password.Length > 128) return NotFound();
        var result = await client.Send(new("", new("redeem", Code: secret)), ct);
        if (result?.Links?.SingleOrDefault() is not { } link) return NotFound();
        if (result.Verifier != null && passwords.VerifyHashedPassword("share", result.Verifier, password)
            == PasswordVerificationResult.Failed) return StatusCode(403);
        client.Issue(HttpContext, "fs_link_" + link.Id, link.Id, 60);
        return Ok(new { link.Id, link.Label, link.Play, link.Download, count = link.Media.Length });
    }

    [AllowAnonymous]
    [HttpGet("shared/{id}/{index:int}")]
    [EndpointSummary("Serve one item of a public share")]
    [EndpointDescription("Rechecks the browser ticket, share expiry, item membership and permission before each playback or attachment request.")]
    public async Task<IActionResult> Shared(string id, int index, [FromQuery] bool download, CancellationToken ct)
    {
        if (id.Length != 64 || !id.All(char.IsAsciiHexDigit) || client.Ticket(HttpContext, "fs_link_" + id) != id)
            return NotFound();
        var result = await client.Send(new("", new("stream", Code: id)), ct);
        if (result?.Links?.SingleOrDefault() is not { } link || index < 0 || index >= link.Media.Length ||
            !(download ? link.Download : link.Play)) return NotFound();
        var file = await Resolve(link.Media[index], ct);
        if (file == null) return NotFound();
        var type = MediaBlobServing.InferContentType(file.StoragePath);
        if (!type.StartsWith("video/") && !type.StartsWith("audio/")) type = "application/octet-stream";
        Response.Headers.XContentTypeOptions = "nosniff";
        if (download)
        {
            var extension = Path.GetExtension(file.StoragePath);
            if (type == "application/octet-stream" || !extension.Skip(1).All(char.IsAsciiLetterOrDigit)) extension = ".bin";
            Response.Headers.ContentDisposition = $"attachment; filename=video-{index + 1}{extension}";
        }
        return await this.ServeBlobAsync(storage, logger, file.StorageKey, file.StoragePath,
            "shared media", type, cacheControl: "private, no-store", cancellationToken: ct);
    }

    private async Task<MediaStreamLocationDto?> Resolve(Guid media, CancellationToken ct)
    {
        var result = await bus.RequestAsync<MediaStreamResolveRequestMessage, MediaStreamResolveResponseMessage>(
            MediaStreamSubjects.Resolve, new() { MediaGuid = media }, TimeSpan.FromSeconds(10), ct);
        return result?.Success == true ? result.Item : null;
    }
}
