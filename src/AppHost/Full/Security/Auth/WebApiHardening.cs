namespace WebAPI.Auth;

public static class WebApiHardening
{
    public static void ValidateStartup(FrostStreamAuthOptions options, bool isProduction)
    {
        Require(options.Authority, "Auth:Authority");
        Require(options.PublicOrigin, "Auth:PublicOrigin");
        Require(options.ClientId, "Auth:ClientId");
        Require(options.ClientSecret, "Auth:ClientSecret");
        Require(options.Scopes, "Auth:Scopes");

        RequireHttpUri(options.Authority, "Auth:Authority");
        if (!string.IsNullOrWhiteSpace(options.PublicAuthority))
        {
            RequireHttpUri(options.PublicAuthority, "Auth:PublicAuthority");
        }

        if (!Uri.TryCreate(options.PublicOrigin, UriKind.Absolute, out var publicOrigin) ||
            (publicOrigin.Scheme != Uri.UriSchemeHttp && publicOrigin.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException("Auth:PublicOrigin must be an absolute HTTP(S) origin.");
        }

        if (publicOrigin.AbsolutePath != "/" || !string.IsNullOrEmpty(publicOrigin.Query) || !string.IsNullOrEmpty(publicOrigin.Fragment))
        {
            throw new InvalidOperationException("Auth:PublicOrigin must contain only scheme, host, and optional port.");
        }

        var issuer = new Uri(options.Authority);
        if (issuer.GetLeftPart(UriPartial.Authority) + "/auth/v1/" != options.Authority ||
            issuer.UserInfo.Length != 0 || (issuer.Scheme != "https" && !issuer.IsLoopback))
            throw new InvalidOperationException("Auth:Authority must be the canonical Rauthy issuer ending in /auth/v1/.");
        if (!string.IsNullOrEmpty(options.PublicAuthority) && options.PublicAuthority != options.Authority)
            throw new InvalidOperationException("Auth:PublicAuthority must match Auth:Authority.");
        Require(options.Audience, "Auth:Audience");
        if (options.Audience == options.ClientId)
            throw new InvalidOperationException("Auth:Audience must be distinct from Auth:ClientId.");
        if (options.LoopbackBackchannel.Length > 0 &&
            (isProduction || !issuer.IsLoopback || issuer.Scheme != "http" || options.RequireHttpsMetadata ||
             options.LoopbackBackchannel != "http://rauthy:8080" || options.PublicAuthority != options.Authority))
            throw new InvalidOperationException("Auth:LoopbackBackchannel is restricted to local HTTP Compose development.");

        var scopes = options.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!scopes.ToHashSet(StringComparer.Ordinal).SetEquals(FrostStreamAuthOptions.RequiredScopes.Split(' ')))
            throw new InvalidOperationException("Auth:Scopes must contain openid profile email groups.");

        if (options.SessionLifetimeDays is < 1 or > 30)
        {
            throw new InvalidOperationException("Auth:SessionLifetimeDays must be between 1 and 30 days.");
        }

        if (options.RefreshSkewSeconds is < 15 or > 600)
        {
            throw new InvalidOperationException("Auth:RefreshSkewSeconds must be between 15 and 600 seconds.");
        }

        if (isProduction)
        {
            Require(options.DataProtectionKeysPath, "Auth:DataProtectionKeysPath");
            RequireHttps(publicOrigin, "Auth:PublicOrigin");
            RequireHttps(issuer, "Auth:Authority");
            if (!options.RequireHttpsMetadata)
                throw new InvalidOperationException("Auth:RequireHttpsMetadata must be enabled in production.");

            if (!options.SecureCookies)
            {
                throw new InvalidOperationException("Auth:SecureCookies must be enabled in production.");
            }

            var browserAuthority = new Uri(
                string.IsNullOrWhiteSpace(options.PublicAuthority) ? options.Authority : options.PublicAuthority,
                UriKind.Absolute);
            RequireHttps(browserAuthority, "Auth:PublicAuthority");
        }
    }

    private static void Require(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"{name} must be configured for Full.");
        }
    }

    private static void RequireHttps(Uri uri, string name)
    {
        if (uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException($"{name} must use HTTPS in production.");
        }
    }

    private static void RequireHttpUri(string value, string name)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException($"{name} must be an absolute HTTP(S) URI.");
        }
    }
}
