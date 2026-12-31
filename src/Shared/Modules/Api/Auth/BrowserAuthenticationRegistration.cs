using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Identity;

namespace WebAPI.Auth;

public static class BrowserAuthenticationRegistration
{
    public static void AddBrowserAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<BrowserSettingsStore>();
        services.AddSingleton<BrowserRoles>();
        services.AddMemoryCache();
        services.AddScoped<HouseholdPasskeys>();
        services.AddIdentityCore<HouseholdAccount>().AddUserStore<HouseholdPasskeyStore>();
        services.AddScoped<IPasskeyHandler<HouseholdAccount>, PasskeyHandler<HouseholdAccount>>();
        services.Configure<IdentityPasskeyOptions>(options =>
        {
            options.UserVerificationRequirement = "required";
            options.ValidateOrigin = context => ValueTask.FromResult(!context.CrossOrigin &&
                ProfileOidc.SecureUrl(context.Origin, originOnly: true) &&
                new Uri(context.Origin).Authority.Equals(context.HttpContext.Request.Host.Value, StringComparison.OrdinalIgnoreCase));
        });
        services.AddHttpClient(ProfileOidc.Scheme, client => client.Timeout = TimeSpan.FromSeconds(8))
            .RemoveAllLoggers()
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, ProfileAuthentication>(ProfileAuthentication.SchemeName, _ => { })
            .AddCookie(ProfileAuthentication.Cookie, options =>
            {
                options.Cookie.Name = "fs_profile";
                options.Cookie.HttpOnly = true;
                options.Cookie.IsEssential = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = configuration.GetValue<bool>("Auth:SecureCookies")
                    ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
                options.ExpireTimeSpan = TimeSpan.FromDays(14);
                options.SlidingExpiration = false;
            })
            .AddOpenIdConnect(ProfileOidc.Scheme, _ => { });
        services.AddOptions<OpenIdConnectOptions>(ProfileOidc.Scheme)
            .Configure<BrowserSettingsStore, IHttpClientFactory>(ProfileOidc.Configure);
    }
}

public sealed class BrowserSettingsMiddleware(RequestDelegate next, ILogger<BrowserSettingsMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, BrowserSettingsStore store)
    {
        BrowserSettings settings;
        try { settings = await store.LoadAsync(context.RequestAborted); }
        catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested)
        {
            logger.LogError("Authentication settings unavailable ({Error})", ex.GetType().Name);
            context.Response.StatusCode = 503;
            return;
        }
        context.Features.Set(settings);
        var path = context.Request.Path;
        if ((!settings.Bundled && path.StartsWithSegments("/auth/callback")) ||
            ((settings.Mode != LoginMode.Oidc || settings.Bundled) && path.StartsWithSegments(ProfileOidc.Callback)))
        {
            context.Response.StatusCode = 404;
            return;
        }
        await next(context);
    }
}
