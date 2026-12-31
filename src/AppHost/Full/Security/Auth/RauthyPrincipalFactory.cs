using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Shared.Auth;

namespace WebAPI.Auth;

/// <summary>Build the same application identity for a bearer request and a protected BFF ticket.</summary>
public sealed class RauthyPrincipalFactory(
    IOptions<FrostStreamAuthOptions> options,
    IHttpClientFactory clients,
    IIdentityResolver identities,
    RauthyDirectoryService directory,
    ISessionSynchronizationService synchronization)
{
    public const string ExternalSubject = "froststream:external_sub";

    private sealed record Profile(string Sub, string? Id, string? Name, string? Email, string[]? Groups,
        [property: JsonPropertyName("preferred_username")] string? Username);

    // Serialize the live membership read and tuple reconciliation for concurrent requests
    // on this WebAPI instance. Fixed stripes keep the number of locks bounded.
    private static readonly SemaphoreSlim[] Locks = Enumerable.Range(0, 256).Select(_ => new SemaphoreSlim(1)).ToArray();

    internal static string ValidateClaims(ClaimsIdentity raw, FrostStreamAuthOptions auth, string? expected = null)
    {
        string? Single(string type) => raw.FindAll(type).ToArray() is [var claim] ? claim.Value : null;
        var sub = Single("sub");
        if (!raw.IsAuthenticated || Single("iss") != auth.Authority || Single("azp") != auth.ClientId ||
            Single("typ") != "Bearer" || !raw.HasClaim("aud", auth.Audience) ||
            string.IsNullOrWhiteSpace(sub) || (expected is not null && expected != sub))
            throw new SecurityTokenValidationException("Unexpected access token identity or purpose.");
        return sub;
    }

    public async Task<ClaimsPrincipal> CreateAsync(ClaimsIdentity raw, string accessToken, CancellationToken ct,
        string? expectedSubject = null)
    {
        var external = ValidateClaims(raw, options.Value);
        using var http = clients.CreateClient(RauthyDirectoryService.ClientName);
        using var request = new HttpRequestMessage(HttpMethod.Get, "oidc/userinfo");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        var profile = await response.Content.ReadFromJsonAsync<Profile>(ct);
        if (profile?.Sub != external || (profile.Id is not null && profile.Id != external) ||
            profile.Groups is null || profile.Groups.Any(g => g is null))
            throw new SecurityTokenValidationException("Unverified UserInfo subject or membership.");

        var gate = Locks[(uint)external.GetHashCode() % Locks.Length];
        await gate.WaitAsync(ct);
        try
        {
            var current = await directory.LookupAsync(external, ct);
            if (!current.Enabled) throw new SecurityTokenValidationException("Disabled identity.");
            var subject = await identities.ResolveSignInAsync(raw, ct);
            if (string.IsNullOrWhiteSpace(subject) || (expectedSubject is not null && subject != expectedSubject))
                throw new SecurityTokenValidationException("Unexpected identity binding.");

            var identity = new ClaimsIdentity(raw.AuthenticationType, AuthConstants.PreferredUsernameClaim, AuthConstants.GroupsClaim);
            identity.AddClaim(new("iss", options.Value.Authority));
            identity.AddClaim(new(ExternalSubject, external));
            identity.AddClaim(new("sub", subject));
            void Add(string type, string? value)
            {
                if (!string.IsNullOrWhiteSpace(value)) identity.AddClaim(new(type, value));
            }
            Add("preferred_username", profile.Username ?? raw.FindFirst("preferred_username")?.Value);
            Add("name", profile.Name ?? raw.FindFirst("name")?.Value ?? current.Name);
            Add("email", profile.Email ?? raw.FindFirst("email")?.Value);

            // An empty directory membership is omitted by Rauthy. Require a scoped
            // UserInfo array and never restore a group from a stale token snapshot.
            foreach (var group in profile.Groups.Intersect(current.Groups ?? [], StringComparer.Ordinal))
                if (group != BrowserRoles.Viewers && BundleManagementValidation.GranteeUser("group", group) is not null)
                    identity.AddClaim(new(AuthConstants.GroupsClaim, group));

            var principal = new ClaimsPrincipal(identity);
            var sync = await synchronization.SynchronizeAsync(principal, ct);
            if (!sync.Success) throw new InvalidOperationException("Session reconciliation unavailable.");
            return principal;
        }
        finally
        {
            gate.Release();
        }
    }
}
