using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WebAPI.Auth;

namespace WebAPI.Features.Auth.Controllers;

public sealed record SignInInput(string Username = "", string Password = "", string? Credential = null);

[ApiController, AllowAnonymous]
[Route("api/auth/signin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SignInController(BrowserSettingsStore store) : ControllerBase
{
    private BrowserSettings Current => BrowserSettings.From(HttpContext)!;
    private HouseholdPasskeys Keys => HttpContext.RequestServices.GetRequiredService<HouseholdPasskeys>();
    private static readonly PasswordHasher<string> Passwords = new();

    [HttpGet]
    [EndpointSummary("Get browser sign-in choices")]
    [EndpointDescription("Returns the active prompt. The household profile list is visible only after any required gateway sign-in.")]
    public async Task<IActionResult> Prompt()
    {
        var s = Current;
        var picker = s.Picker && (s.Mode == LoginMode.None || await ProfileAuthentication.TicketAsync(HttpContext, s) != null);
        return Ok(new
        {
            s.Mode, picker, username = s.Mode == LoginMode.Shared && s.Username.Length > 0,
            password = s.Mode == LoginMode.Profile || (s.Mode == LoginMode.Shared && s.PasswordHash != null),
            passkey = s.Mode == LoginMode.Shared && s.Passkeys.Length > 0,
            profiles = picker || s.Mode == LoginMode.Profile ? s.Profiles.Select(p => p.Name) : [],
            undo = BrowserRecovery.Previous(HttpContext, s.Revision) != null,
            authenticated = User.Identity?.IsAuthenticated == true
        });
    }

    [HttpPost("passkey")]
    [EnableRateLimiting("household-secrets")]
    [EndpointSummary("Begin passkey verification")]
    [EndpointDescription("Creates a single-use household WebAuthn challenge only when shared passkey login is enabled.")]
    public async Task<IActionResult> Passkey()
    {
        if (Current.Mode != LoginMode.Shared || Current.Passkeys.Length == 0) return BadRequest();
        return Content(await Keys.BeginAsync(HttpContext, Current, false), "application/json");
    }

    [HttpPost]
    [RequestSizeLimit(32 * 1024)]
    [EnableRateLimiting("household-secrets")]
    [EndpointSummary("Verify credentials or select a profile")]
    [EndpointDescription("Verifies household or per-profile credentials, or switches profiles within a previously authenticated household session.")]
    public async Task<IActionResult> SignIn(SignInInput input, CancellationToken ct)
    {
        var s = Current;
        if (input.Password == null || input.Username == null) return Denied();
        var profile = s.Profiles.SingleOrDefault(p => p.Name.Equals(input.Username, StringComparison.OrdinalIgnoreCase));
        if (s.Picker && input.Credential == null && input.Password.Length == 0)
        {
            var ticket = await ProfileAuthentication.TicketAsync(HttpContext, s);
            if (profile == null || (s.Mode != LoginMode.None && ticket == null)) return Denied();
            await ProfileAuthentication.IssueAsync(HttpContext, s, profile, ticket?.Properties.ExpiresUtc);
            return Ok(new { picker = false });
        }
        if (s.Mode == LoginMode.Profile)
        {
            if (profile == null || !Verify(profile.PasswordHash, input.Password)) return Denied();
            await ProfileAuthentication.IssueAsync(HttpContext, s, profile);
            return Ok(new { picker = false });
        }
        if (s.Mode != LoginMode.Shared) return Denied();
        if (input.Credential != null)
        {
            var key = await Keys.FinishAsync(HttpContext, s, false, input.Credential);
            if (key == null) return Denied();
            var keys = s.Passkeys.Select(p => p.CredentialId.SequenceEqual(key.CredentialId) ? key : p).ToArray();
            if (await store.SaveAsync(s, s with { Passkeys = keys }, false, ct) == null) return Denied();
        }
        else if (!Verify(s.PasswordHash, input.Password) || (s.Username.Length > 0 && input.Username != s.Username))
            return Denied();

        await ProfileAuthentication.IssueAsync(HttpContext, s, null);
        return Ok(new { picker = true });
    }

    [HttpPost("undo")]
    [EndpointSummary("Undo an OIDC activation")]
    [EndpointDescription("Restores the previous configuration only for the administrator browser holding the short-lived activation receipt.")]
    public async Task<IActionResult> Undo(CancellationToken ct)
    {
        var previous = BrowserRecovery.Previous(HttpContext, Current.Revision);
        if (previous == null || await store.SaveAsync(Current, previous, true, ct) == null) return Denied();
        BrowserRecovery.Complete(HttpContext);
        return NoContent();
    }

    private BadRequestObjectResult Denied() => BadRequest(new { error = "Sign-in failed. Check your credentials and try again." });

    private static bool Verify(string? hash, string password) =>
        hash != null && password.Length is > 0 and <= 256 &&
        Passwords.VerifyHashedPassword("", hash, password) != PasswordVerificationResult.Failed;
}
