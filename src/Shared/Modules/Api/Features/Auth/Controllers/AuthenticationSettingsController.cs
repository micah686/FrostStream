using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Shared.Deployment;
using WebAPI.Auth;

namespace WebAPI.Features.Auth.Controllers;

public sealed record ProfileEdit(string? Subject, string Name, string? Password = null,
    string OidcIdentity = "", string ProxyIdentity = "");

public sealed record AuthenticationEdit(Guid Revision, LoginMode Mode, bool Activate, ProfileEdit[] Profiles,
    string Username = "", string? Password = null, bool ClearPassword = false, string? Passkey = null,
    int[]? RemovePasskeys = null, SsoConfiguration? Oidc = null, string? ClientSecret = null,
    ProxyConfiguration? Proxy = null, string? ProxyKey = null);

[ApiController]
[Route("api/auth/settings")]
[Authorize(Policy = AuthPolicies.ManageAuthentication)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AuthenticationSettingsController(BrowserSettingsStore store, DeploymentOptions deployment,
    IHttpClientFactory clients, IConfiguration configuration) : ControllerBase
{
    private BrowserSettings Current => BrowserSettings.From(HttpContext)!;
    private static readonly PasswordHasher<string> Passwords = new();

    [HttpGet]
    [EndpointSummary("Read sign-in settings")]
    [EndpointDescription("Returns editable profile names, provider mappings and credential status. Stored secrets and verifiers are omitted.")]
    public IActionResult Get()
    {
        var s = Current;
        var full = deployment.Mode == DeploymentMode.Full;
        return Ok(new
        {
            s.Revision, s.Mode, s.Username, hasPassword = s.PasswordHash != null,
            passkeys = s.Passkeys.Select(p => p.CreatedAt),
            profiles = s.Profiles.Select(p => new { p.Subject, p.Name, hasPassword = p.PasswordHash != null, p.OidcIdentity, p.ProxyIdentity }),
            s.Oidc, hasClientSecret = s.ClientSecret != null, s.Proxy, hasProxyKey = s.ProxyKey != null,
            peer = HttpContext.Connection.RemoteIpAddress?.ToString(),
            bundled = full ? new { issuer = configuration["Auth:Authority"], clientId = configuration["Auth:ClientId"],
                origin = configuration["Auth:PublicOrigin"] } : null
        });
    }

    [HttpPost("passkey")]
    [EndpointSummary("Begin enrolling a household passkey")]
    [EndpointDescription("Creates a short-lived challenge for the administrator to register a new shared household passkey.")]
    public async Task<IActionResult> Passkey()
    {
        var keys = HttpContext.RequestServices.GetRequiredService<HouseholdPasskeys>();
        return Content(await keys.BeginAsync(HttpContext, Current, true), "application/json");
    }

    [HttpPost("test")]
    [EnableRateLimiting("household-secrets")]
    [EndpointSummary("Test OpenID Connect discovery")]
    [EndpointDescription("Checks the exact issuer, authorization and token endpoints and availability of provider signing keys without changing the sign-in method.")]
    public async Task<IActionResult> Test(SsoConfiguration oidc, CancellationToken ct) =>
        await ProfileOidc.TestAsync(oidc.Issuer, clients, ct) ? NoContent() : Invalid("Discovery failed. Check the issuer URL and signing keys.");

    [HttpPut]
    [RequestSizeLimit(128 * 1024)]
    [EndpointSummary("Configure or activate browser authentication")]
    [EndpointDescription("Validates the chosen method and all profiles, then commits a revision and revokes sessions affected by active sign-in changes.")]
    public async Task<IActionResult> Save(AuthenticationEdit input, CancellationToken ct)
    {
        var old = Current;
        if (old.Revision != input.Revision) return Conflict(new { error = "Settings changed. Reload this page." });
        if (!Enum.IsDefined(input.Mode) || input.Profiles.Length is < 1 or > 32 ||
            input.Profiles.Any(p => p == null || string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > 64 ||
                p.Name.Any(char.IsControl) || p.OidcIdentity.Length > 256 || p.ProxyIdentity.Length > 256) ||
            input.Profiles[0].Subject != old.Profiles[0].Subject ||
            input.Profiles.Select(x => x.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != input.Profiles.Length)
            return Invalid("Keep the primary administrator and use unique names for up to 32 profiles.");

        var profiles = new List<LoginProfile>();
        foreach (var edit in input.Profiles)
        {
            var profile = edit.Subject == null ? new LoginProfile(Guid.NewGuid().ToString(), edit.Name)
                : old.Profiles.SingleOrDefault(p => p.Subject == edit.Subject);
            if (profile == null || profiles.Any(x => x.Subject == profile.Subject)) return Invalid("Unknown or duplicate profile.");
            profile = profile with { Name = edit.Name.Trim() };
            if (input.Mode == LoginMode.Profile && !string.IsNullOrEmpty(edit.Password))
            {
                if (!ValidPassword(edit.Password)) return Invalid("Use 10–256 characters per password.");
                profile = profile with { PasswordHash = Passwords.HashPassword(profile.Subject, edit.Password) };
            }
            if (input.Mode == LoginMode.Oidc) profile = profile with { OidcIdentity = edit.OidcIdentity.Trim() };
            if (input.Mode == LoginMode.Proxy) profile = profile with { ProxyIdentity = edit.ProxyIdentity.Trim() };
            profiles.Add(profile);
        }

        var next = old with { Profiles = profiles.ToArray(), Mode = input.Activate ? input.Mode : old.Mode };
        if (input.Mode == LoginMode.Shared)
        {
            if (input.Username.Length > 64) return Invalid("Use a username of at most 64 characters.");
            var hash = input.ClearPassword ? null : old.PasswordHash;
            if (!string.IsNullOrEmpty(input.Password))
            {
                if (!ValidPassword(input.Password)) return Invalid("Use a password of 10–256 characters.");
                hash = Passwords.HashPassword("household", input.Password);
            }
            var keys = old.Passkeys.Where((_, i) => input.RemovePasskeys?.Contains(i) != true).ToList();
            if (input.Passkey != null)
            {
                var handler = HttpContext.RequestServices.GetRequiredService<HouseholdPasskeys>();
                var key = await handler.FinishAsync(HttpContext, old, true, input.Passkey);
                if (key == null || keys.Count >= 10 || keys.Any(p => p.CredentialId.SequenceEqual(key.CredentialId)))
                    return Invalid("Unable to register this passkey. Use a new key and register up to 10 devices.");
                keys.Add(key);
            }
            next = next with { Username = input.Username.Trim(), PasswordHash = hash, Passkeys = keys.ToArray() };
        }
        if (input.Mode == LoginMode.Oidc)
        {
            if (input.Oidc is not { } oidc || (oidc.Bundled && deployment.Mode != DeploymentMode.Full))
                return Invalid("Choose an available OIDC provider.");
            var sameClient = oidc.Issuer == old.Oidc.Issuer && oidc.ClientId == old.Oidc.ClientId;
            next = next with { Oidc = oidc, ClientSecret = !string.IsNullOrWhiteSpace(input.ClientSecret)
                ? input.ClientSecret : sameClient ? old.ClientSecret : null };
        }
        if (input.Mode == LoginMode.Proxy)
        {
            if (input.Proxy is not { } proxy) return Invalid("Supply proxy settings.");
            next = next with { Proxy = proxy, ProxyKey = string.IsNullOrWhiteSpace(input.ProxyKey) ? old.ProxyKey : input.ProxyKey };
        }

        var rosterChanged = !old.Profiles.Select(p => (p.Subject, p.Name)).SequenceEqual(profiles.Select(p => (p.Subject, p.Name)));
        var invalidate = input.Activate || input.Mode == old.Mode || (rosterChanged && !old.Bundled);
        if (invalidate && await ValidateActive(next, ct) is { } error) return Invalid(error);
        var saved = await store.SaveAsync(old, next, invalidate, ct);
        if (saved == null) return Conflict(new { error = "Settings changed. Reload this page." });
        if (invalidate && saved.Mode == LoginMode.Oidc && !saved.Bundled)
            BrowserRecovery.Offer(HttpContext, saved.Revision, old);
        return Ok(new { saved.Mode, invalidate });
    }

    private BadRequestObjectResult Invalid(string error) => BadRequest(new { error });
    private static bool ValidPassword(string value) => value.Length is >= 10 and <= 256 && !string.IsNullOrWhiteSpace(value);
    private static bool Mapped(string[] values) =>
        values.All(v => !string.IsNullOrWhiteSpace(v)) && values.Distinct(StringComparer.Ordinal).Count() == values.Length;

    private async Task<string?> ValidateActive(BrowserSettings next, CancellationToken ct)
    {
        switch (next.Mode)
        {
            case LoginMode.Shared when next.PasswordHash == null && next.Passkeys.Length == 0:
                return "Set a household password or register a passkey first.";
            case LoginMode.Profile when next.Profiles.Any(p => p.PasswordHash == null):
                return "Set a password for each profile before activating.";
            case LoginMode.Oidc when !next.Bundled:
                var sso = next.Oidc;
                if (!ProfileOidc.SecureUrl(sso.Origin, true) || string.IsNullOrWhiteSpace(sso.ClientId) ||
                    next.ClientSecret == null || !sso.Scopes.Split(' ').Contains("openid") ||
                    (sso.LogoutUrl.Length > 0 && !ProfileOidc.SecureUrl(sso.LogoutUrl)))
                    return "Supply the app origin, client ID and secret, openid scope and valid HTTPS URLs.";
                if (!sso.Gateway && (string.IsNullOrWhiteSpace(sso.Claim) || !Mapped(next.Profiles.Select(p => p.OidcIdentity).ToArray())))
                    return "Choose an ID token claim and a unique identity for every profile.";
                if (!await ProfileOidc.TestAsync(sso.Issuer, clients, ct)) return "OIDC discovery failed. Check the issuer URL.";
                break;
            case LoginMode.Proxy:
                var proxy = next.Proxy;
                if (!IPAddress.TryParse(proxy.Address, out _) || proxy.Header.Length is < 1 or > 128 ||
                    proxy.Header.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '-')) ||
                    next.ProxyKey is not { Length: >= 32 and <= 256 } || next.ProxyKey.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_') ||
                    (proxy.LogoutUrl.Length > 0 && !ProfileOidc.SecureUrl(proxy.LogoutUrl)))
                    return "Check the trusted IP, header, proxy key and optional logout URL.";
                if (!Mapped(next.Profiles.Select(p => p.ProxyIdentity).ToArray()) || next.Profiles.Any(p => p.ProxyIdentity.Contains(',')))
                    return "Supply a unique proxy identity for every profile.";
                if (proxy.Identify(HttpContext, next.ProxyKey) != next.Profiles[0].ProxyIdentity)
                    return "Activate through the trusted proxy as the primary administrator. Check its IP, key and identity header.";
                break;
        }
        return null;
    }
}
