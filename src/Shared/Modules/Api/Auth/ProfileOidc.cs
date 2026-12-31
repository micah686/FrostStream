using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace WebAPI.Auth;

/// <summary>Standard OIDC clients use separate state, callback and tickets from the bundled directory.</summary>
public static class ProfileOidc
{
    public const string Scheme = "ProfileOidc";
    public const string Callback = "/auth/oidc/callback";

    public static bool SecureUrl(string url, bool originOnly = false) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.UserInfo.Length == 0 &&
        (uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback)) &&
        uri.Fragment.Length == 0 && (!originOnly || url == uri.GetLeftPart(UriPartial.Authority));

    private static ConfigurationManager<OpenIdConnectConfiguration> Discovery(string issuer, HttpClient http) =>
        new(issuer.TrimEnd('/') + "/.well-known/openid-configuration", new VerifiedDiscovery(issuer),
            new HttpDocumentRetriever(http) { RequireHttps = issuer.StartsWith("https://", StringComparison.OrdinalIgnoreCase) });

    private sealed class VerifiedDiscovery(string issuer) : IConfigurationRetriever<OpenIdConnectConfiguration>
    {
        public async Task<OpenIdConnectConfiguration> GetConfigurationAsync(string address, IDocumentRetriever retriever, CancellationToken ct)
        {
            var metadata = await OpenIdConnectConfigurationRetriever.GetAsync(address, retriever, ct);
            if (metadata.Issuer != issuer || !SecureUrl(metadata.AuthorizationEndpoint) ||
                !SecureUrl(metadata.TokenEndpoint) || !SecureUrl(metadata.JwksUri) || metadata.SigningKeys.Count == 0)
                throw new InvalidDataException("Invalid issuer metadata.");
            return metadata;
        }
    }

    public static async Task<bool> TestAsync(string issuer, IHttpClientFactory clients, CancellationToken ct)
    {
        if (!SecureUrl(issuer) || issuer.Contains('?')) return false;
        using var client = clients.CreateClient(Scheme);
        try
        {
            await Discovery(issuer, client).GetConfigurationAsync(ct);
            return true;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return false; }
    }

    public static void Configure(OpenIdConnectOptions options, BrowserSettingsStore store, IHttpClientFactory clients)
    {
        options.SignInScheme = ProfileAuthentication.Cookie;
        options.CallbackPath = Callback;
        options.RemoteSignOutPath = PathString.Empty;
        options.SignedOutCallbackPath = PathString.Empty;
        options.MapInboundClaims = false;
        var settings = store.Current;
        if (settings.Mode != LoginMode.Oidc || settings.Bundled)
        {
            // ASP.NET initializes every remote scheme on every request, even when it is inactive.
            options.ClientId = "inactive";
            options.Configuration = new OpenIdConnectConfiguration();
            return;
        }

        var sso = settings.Oidc;
        options.Authority = sso.Issuer;
        options.ClientId = sso.ClientId;
        options.ClientSecret = settings.ClientSecret;
        options.Backchannel = clients.CreateClient(Scheme);
        options.ConfigurationManager = Discovery(sso.Issuer, options.Backchannel);
        options.ResponseType = OpenIdConnectResponseType.Code;
        options.ResponseMode = OpenIdConnectResponseMode.Query;
        options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
        options.UsePkce = true;
        options.SaveTokens = false;
        options.TokenValidationParameters.ValidIssuer = sso.Issuer;
        options.TokenValidationParameters.ValidAudience = sso.ClientId;
        options.TokenValidationParameters.IgnoreTrailingSlashWhenValidatingAudience = false;
        options.Scope.Clear();
        foreach (var scope in sso.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            options.Scope.Add(scope);
        options.NonceCookie.SameSite = options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.NonceCookie.SecurePolicy = options.CorrelationCookie.SecurePolicy =
            sso.Origin.StartsWith("https:") ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
        options.Events.OnRedirectToIdentityProvider = context =>
        {
            context.ProtocolMessage.RedirectUri = sso.Origin + Callback;
            return Task.CompletedTask;
        };
        options.Events.OnAuthorizationCodeReceived = context =>
        {
            if (context.Properties?.GetString(ProfileAuthentication.EpochClaim) != settings.Epoch.ToString() ||
                settings.Epoch != store.Current.Epoch)
                context.Fail("Configuration changed.");
            return Task.CompletedTask;
        };
        options.Events.OnTokenValidated = context =>
        {
            var token = context.SecurityToken;
            var azp = context.Principal?.FindFirst("azp")?.Value;
            if (token.Issuer != sso.Issuer || string.IsNullOrWhiteSpace(token.Subject) ||
                ((azp != null || token.Audiences.Count() > 1) && azp != sso.ClientId))
                context.Fail("Invalid identity token.");
            return Task.CompletedTask;
        };
        options.Events.OnTicketReceived = context =>
        {
            LoginProfile? profile = null;
            if (!sso.Gateway)
            {
                if (context.Principal?.FindAll(sso.Claim).ToArray() is [var claim])
                    profile = settings.Profiles.SingleOrDefault(x => x.OidcIdentity == claim.Value);
                if (profile == null)
                {
                    context.HandleResponse();
                    context.Response.Redirect("/signin?error=mapping");
                    return Task.CompletedTask;
                }
            }
            else context.ReturnUri = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(
                "/signin", "returnTo", LocalReturnPath.Normalize(context.ReturnUri, "/"));

            context.Principal = ProfileAuthentication.TicketPrincipal(settings, profile);
            context.Properties!.ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8);
            return Task.CompletedTask;
        };
        options.Events.OnRemoteFailure = context =>
        {
            context.HandleResponse();
            context.Response.Redirect("/signin?error=provider");
            return Task.CompletedTask;
        };
    }
}
