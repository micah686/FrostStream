using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Shared.Auth;
using Shared.Deployment;
using Shared.Secrets;

namespace WebAPI.Auth;

[JsonConverter(typeof(JsonStringEnumConverter<LoginMode>))]
public enum LoginMode { None, Shared, Profile, Oidc, Proxy }

public sealed record LoginProfile(string Subject, string Name, string? PasswordHash = null,
    string OidcIdentity = "", string ProxyIdentity = "");

public sealed record SsoConfiguration(bool Bundled = false, string Issuer = "", string ClientId = "froststream",
    string Scopes = "openid profile email", string Origin = "", string Claim = "sub",
    bool Gateway = false, string LogoutUrl = "");

public sealed record ProxyConfiguration(string Header = "Remote-User", string Address = "", string LogoutUrl = "")
{
    public const string KeyHeader = "X-FrostStream-Proxy-Key";

    public string? Identify(HttpContext context, string? key)
    {
        var peer = context.Connection.RemoteIpAddress;
        var headers = context.Request.Headers;
        if (Header.Equals(KeyHeader, StringComparison.OrdinalIgnoreCase) || peer == null || !IPAddress.TryParse(Address, out var trusted) ||
            !peer.MapToIPv6().Equals(trusted.MapToIPv6()) || string.IsNullOrEmpty(key) ||
            headers[KeyHeader] is not [string supplied] ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(supplied), Encoding.UTF8.GetBytes(key)) ||
            headers[Header] is not [string value] || value.Contains(',') || string.IsNullOrWhiteSpace(value))
            return null;
        return value;
    }
}

// This document is confidential. Only project explicitly selected fields to the administration API.
public sealed record BrowserSettings(LoginMode Mode, LoginProfile[] Profiles, SsoConfiguration Oidc)
{
    public Guid Revision { get; init; }
    public Guid Epoch { get; init; }
    public string Username { get; init; } = "";
    public string? PasswordHash { get; init; }
    public UserPasskeyInfo[] Passkeys { get; init; } = [];
    public string? ClientSecret { get; init; }
    public ProxyConfiguration Proxy { get; init; } = new();
    public string? ProxyKey { get; init; }

    [JsonIgnore] public bool Bundled => Mode == LoginMode.Oidc && Oidc.Bundled;
    [JsonIgnore] public bool Picker => Mode is LoginMode.Shared or LoginMode.None ||
        Mode == LoginMode.Oidc && !Bundled && Oidc.Gateway;
    [JsonIgnore] public bool LocalDefault => Mode == LoginMode.None && Profiles.Length == 1;

    public static BrowserSettings Default(DeploymentOptions deployment)
    {
        var full = deployment.Mode == DeploymentMode.Full;
        return new(full ? LoginMode.Oidc : LoginMode.None,
            [new(full ? Guid.NewGuid().ToString() : AuthConstants.SingleUserSubject, "Admin")],
            new(Bundled: full));
    }

    public static BrowserSettings? From(HttpContext context) => context.Features.Get<BrowserSettings>();

    public ClaimsPrincipal Principal(LoginProfile profile, BrowserRoles roles)
    {
        var identity = new ClaimsIdentity(ProfileAuthentication.SchemeName,
            AuthConstants.PreferredUsernameClaim, AuthConstants.GroupsClaim);
        identity.AddClaim(new(AuthConstants.SubjectClaim, profile.Subject));
        identity.AddClaim(new(ClaimTypes.NameIdentifier, profile.Subject));
        identity.AddClaim(new(AuthConstants.PreferredUsernameClaim, profile.Name));
        identity.AddClaim(new(ProfileAuthentication.EpochClaim, Epoch.ToString()));
        if (profile.Subject == Profiles[0].Subject)
        {
            identity.AddClaim(new(AuthConstants.GroupsClaim, roles.AdminGroup));
            identity.AddClaim(new(AuthConstants.GroupsClaim, "owner"));
        }
        else identity.AddClaim(new(AuthConstants.GroupsClaim, BrowserRoles.Viewers));
        return new(identity);
    }
}

public sealed class BrowserRoles(IConfiguration configuration, DeploymentOptions deployment)
{
    public const string Viewers = "froststream-viewers";
    public string AdminGroup { get; } = deployment.Mode == DeploymentMode.Full
        ? configuration["OpenFga:BootstrapAdminGroup"] ?? "admins" : "admins";
    private readonly string[] owners = (configuration["OpenFga:BootstrapOwnerSubjects"] ?? "")
        .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    public bool CanManage(ClaimsPrincipal principal) =>
        principal.Identity?.IsAuthenticated == true &&
        principal.Identity.AuthenticationType is not (Features.Media.CastTokenDefaults.Scheme or Features.Media.PodcastTokenDefaults.Scheme) &&
        (principal.Identity.AuthenticationType == ProfileAuthentication.SchemeName
            ? principal.HasClaim(AuthConstants.GroupsClaim, "owner")
            : principal.HasClaim(AuthConstants.GroupsClaim, AdminGroup) || owners.Contains(AuthConstants.FindSubject(principal)));

    public static bool ViewerEndpoint(EndpointDefinition endpoint) =>
        endpoint.Bundle is Bundles.Media or Bundles.Metadata or Bundles.Notifications ||
        endpoint.Id.StartsWith("user-playlists.", StringComparison.Ordinal);
}

/// <summary>One WebAPI owns the snapshot. Publish a change only after its encrypted write succeeds.</summary>
public sealed class BrowserSettingsStore(ISecretStore secrets, DeploymentOptions deployment,
    IOptionsMonitorCache<OpenIdConnectOptions> options)
{
    private const string Path = "froststream/browser-auth";
    private readonly SemaphoreSlim gate = new(1, 1);
    private volatile BrowserSettings? current;
    public BrowserSettings Current => current ?? throw new InvalidOperationException("Authentication has not been loaded.");

    public async Task<BrowserSettings> LoadAsync(CancellationToken ct)
    {
        if (current is { } loaded) return loaded;
        await gate.WaitAsync(ct);
        try
        {
            if (current != null) return current;
            var data = await secrets.ReadAsync(Path, ct);
            return current = data == null ? BrowserSettings.Default(deployment)
                : JsonSerializer.Deserialize<BrowserSettings>(data["settings"])
                  ?? throw new InvalidDataException("Invalid authentication settings.");
        }
        finally { gate.Release(); }
    }

    public async Task<BrowserSettings?> SaveAsync(BrowserSettings expected, BrowserSettings update,
        bool invalidate, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (expected.Revision != Current.Revision) return null;
            var next = update with { Revision = Guid.NewGuid(), Epoch = invalidate ? Guid.NewGuid() : expected.Epoch };
            await secrets.WriteAsync(Path,
                new Dictionary<string, string> { ["settings"] = JsonSerializer.Serialize(next) }, ct);
            current = next;
            if (invalidate) options.TryRemove(ProfileOidc.Scheme);
            return next;
        }
        finally { gate.Release(); }
    }
}
