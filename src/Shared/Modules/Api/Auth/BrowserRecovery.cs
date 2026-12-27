using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;

namespace WebAPI.Auth;

// A discovery probe cannot verify a client's secret or its claim mappings. Let only the activating
// browser undo that change for ten minutes, until successful admin sign-in, a subsequent write or restart.
internal static class BrowserRecovery
{
    private const string Cookie = "fs_oidc_undo";
    private sealed record Undo(Guid Revision, BrowserSettings Previous);

    public static void Offer(HttpContext context, Guid revision, BrowserSettings previous)
    {
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var ttl = TimeSpan.FromMinutes(10);
        context.RequestServices.GetRequiredService<IMemoryCache>().Set(key, new Undo(revision, previous), ttl);
        context.Response.Cookies.Append(Cookie, key, new CookieOptions
        {
            Path = "/api/auth", SameSite = SameSiteMode.Strict, HttpOnly = true,
            Secure = context.Request.IsHttps || context.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("Auth:SecureCookies"),
            MaxAge = ttl
        });
    }

    public static void Complete(HttpContext context)
    {
        if (context.Request.Cookies[Cookie] is not { } key) return;
        context.RequestServices.GetRequiredService<IMemoryCache>().Remove(key);
        context.Response.Cookies.Delete(Cookie, new CookieOptions { Path = "/api/auth" });
    }

    public static BrowserSettings? Previous(HttpContext context, Guid revision) =>
        context.Request.Cookies[Cookie] is { } key &&
        context.RequestServices.GetRequiredService<IMemoryCache>().Get<Undo>(key) is { } undo &&
        undo.Revision == revision ? undo.Previous : null;
}
