using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Shared.Auth;
using Shared.Deployment;
using WebAPI.Features.Media;

namespace WebAPI.Auth;

public sealed class ProfileAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder, ISessionSynchronizationService synchronization,
    IMemoryCache cache, BrowserRoles roles, DeploymentOptions deployment)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "FrostStreamProfile";
    public const string Cookie = "ProfileTicket";
    public const string EpochClaim = "fs_epoch";

    public static string Select(HttpContext context)
    {
        if (context.Request.Query.ContainsKey(CastTokenDefaults.QueryParameter)) return CastTokenDefaults.Scheme;
        if (context.Request.Query.ContainsKey(PodcastTokenDefaults.QueryParameter)) return PodcastTokenDefaults.Scheme;
        return SchemeName;
    }

    public static async Task<AuthenticationTicket?> TicketAsync(HttpContext context, BrowserSettings settings)
    {
        var result = await context.AuthenticateAsync(Cookie);
        return result.Succeeded && result.Principal?.FindFirst(EpochClaim)?.Value == settings.Epoch.ToString()
            ? result.Ticket : null;
    }

    public static ClaimsPrincipal TicketPrincipal(BrowserSettings settings, LoginProfile? profile)
    {
        var identity = new ClaimsIdentity(Cookie);
        identity.AddClaim(new(EpochClaim, settings.Epoch.ToString()));
        if (profile != null) identity.AddClaim(new(AuthConstants.SubjectClaim, profile.Subject));
        return new(identity);
    }

    public static Task IssueAsync(HttpContext context, BrowserSettings settings, LoginProfile? profile,
        DateTimeOffset? expires = null) =>
        context.SignInAsync(Cookie, TicketPrincipal(settings, profile),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = expires });

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (BrowserSettings.From(Context) is not { Bundled: false } settings) return AuthenticateResult.NoResult();
        DateTimeOffset? expires = null;
        LoginProfile? profile;
        if (settings.Mode == LoginMode.Proxy)
        {
            var value = settings.Proxy.Identify(Context, settings.ProxyKey);
            profile = settings.Profiles.SingleOrDefault(x => x.ProxyIdentity == value);
        }
        else if (settings.LocalDefault) profile = settings.Profiles[0];
        else
        {
            var session = await TicketAsync(Context, settings);
            expires = session?.Properties.ExpiresUtc;
            var subject = session?.Principal.FindFirst(AuthConstants.SubjectClaim)?.Value;
            profile = settings.Profiles.SingleOrDefault(x => x.Subject == subject);
        }
        if (profile == null) return AuthenticateResult.NoResult();

        var principal = settings.Principal(profile, roles);
        // Profile membership is fixed for this epoch. Avoid a write on every segment/range request.
        if (deployment.Mode != DeploymentMode.Lite || settings.Revision != Guid.Empty)
        {
            var key = (settings.Epoch, profile.Subject);
            if (!cache.TryGetValue(key, out _))
            {
                var sync = await synchronization.SynchronizeAsync(principal, Context.RequestAborted);
                if (!sync.Success)
                {
                    Context.Features.Set(sync);
                    return AuthenticateResult.Fail("Profile synchronization failed.");
                }
                cache.Set(key, true, TimeSpan.FromMinutes(10));
            }
        }
        // Preserve the original sessionless Lite API for a single local owner.
        if (deployment.Mode == DeploymentMode.Full || !settings.LocalDefault || Request.Path.StartsWithSegments("/api/auth"))
            Context.Items[BffAuthenticationDefaults.CookieScheme] = BffAuthenticationDefaults.CookieScheme;
        return AuthenticateResult.Success(new AuthenticationTicket(principal, new AuthenticationProperties { ExpiresUtc = expires }, SchemeName));
    }

    public static IActionResult Login(HttpContext context, string destination)
    {
        var settings = BrowserSettings.From(context)!;
        if (settings.Mode == LoginMode.Oidc)
        {
            var properties = new AuthenticationProperties { RedirectUri = destination };
            properties.Items[EpochClaim] = settings.Epoch.ToString();
            return new ChallengeResult(settings.Bundled ? BffAuthenticationDefaults.OpenIdConnectScheme : ProfileOidc.Scheme, properties);
        }
        if (settings.LocalDefault || (settings.Mode == LoginMode.Proxy && context.User.Identity?.IsAuthenticated == true))
            return new LocalRedirectResult(destination);
        return new LocalRedirectResult(QueryHelpers.AddQueryString("/signin", "returnTo", destination));
    }

    public static async Task<IActionResult> LogoutAsync(HttpContext context)
    {
        await context.SignOutAsync(Cookie);
        var settings = BrowserSettings.From(context)!;
        var url = settings.Mode switch
        {
            LoginMode.Oidc => settings.Oidc.LogoutUrl,
            LoginMode.Proxy => settings.Proxy.LogoutUrl,
            _ => ""
        };
        return new OkObjectResult(new { providerLogoutUrl = url.Length > 0 ? url : "/signin" });
    }
}
