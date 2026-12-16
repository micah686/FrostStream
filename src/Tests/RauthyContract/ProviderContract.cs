using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using WebAPI.Auth;

sealed class ContractFailure(string message) : Exception(message);

sealed class ProviderContract(Fixture fixture, OpenIdConnectConfiguration metadata, HttpClient http)
{
    private const string Client = "froststream-bff";
    private const string Api = "froststream-api";
    private readonly Dictionary<string, Tokens> _initial = [];
    private readonly Dictionary<string, string> _refreshed = [];
    private readonly SemaphoreSlim _gate = new(1);
    private sealed record Tokens(string Access, string Refresh, string Subject, DateTime Expires);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new ContractFailure(message);
    }

    public void CheckDiscovery()
    {
        var prefix = fixture.Issuer + "oidc/";
        Require(metadata.Issuer == fixture.Issuer && metadata.AuthorizationEndpoint == prefix + "authorize" &&
                metadata.TokenEndpoint == prefix + "token" && metadata.UserInfoEndpoint == prefix + "userinfo" &&
                metadata.EndSessionEndpoint == prefix + "logout" && metadata.JwksUri == prefix + "certs",
            "Discovery issuer or endpoint mismatch");
        Require(metadata.SigningKeys.Count > 0 && metadata.CodeChallengeMethodsSupported.Contains("S256") &&
                metadata.TokenEndpointAuthMethodsSupported.Contains("client_secret_post"),
            "Missing signing keys, PKCE or form client authentication");
    }

    // Called only on successful cookie requests to /me. Credentials stay inside
    // this process, including when testing the bearer handler over loopback.
    public async Task CheckSessionAsync(AuthenticationProperties properties)
    {
        var key = properties.Items[BffAuthenticationDefaults.SessionKeyProperty]!;
        var access = properties.GetTokenValue("access_token")!;
        var id = properties.GetTokenValue("id_token")!;
        var refresh = properties.GetTokenValue("refresh_token");
        Require(!string.IsNullOrEmpty(refresh), "No refresh token without offline_access");

        await _gate.WaitAsync();
        try
        {
            _initial.TryGetValue(key, out var first);
            if (first?.Access == access) return;
            if (_refreshed.TryGetValue(key, out var rotated))
            {
                Require(rotated == access, "Parallel requests obtained distinct refresh results");
                return;
            }
            var jwt = new JsonWebToken(access); // Already validated by BffCookieEvents
            Require(jwt.Issuer == fixture.Issuer && jwt.Alg == "RS256" &&
                    jwt.Audiences.Order().SequenceEqual(new[] { Api, Client }.Order()) &&
                    !string.IsNullOrWhiteSpace(jwt.Subject), "Access token issuer, algorithm, audience or subject");
            Require(jwt.ValidTo - jwt.IssuedAt == TimeSpan.FromSeconds(75), "Unexpected token lifetime");
            // Timing observation only. Rauthy authenticates the refresh token.
            var renewal = new JsonWebToken(refresh!);
            Require(renewal.ValidFrom > renewal.IssuedAt && renewal.ValidFrom <= jwt.ValidTo.AddSeconds(-60) &&
                    renewal.ValidTo > jwt.ValidTo, "Refresh window incompatible with the 60-second lead");
            if (first is not null)
            {
                Require(jwt.Kid != new JsonWebToken(first.Access).Kid, "Refresh did not use the rotated signing key");
                Require(jwt.Subject == first.Subject && jwt.ValidTo > first.Expires && jwt.IssuedAt < first.Expires &&
                        refresh != first.Refresh, "Refresh failed to rotate or changed identity");
            }

            var identity = await ValidateIdAsync(id, jwt.Subject);
            var userInfo = await GetAsync(metadata.UserInfoEndpoint, access, HttpStatusCode.OK);
            var me = fixture.Origin + "/api/auth/me";
            var profile = (await GetAsync(me, access, HttpStatusCode.OK)).GetProperty("profile");
            await GetAsync(me, id, HttpStatusCode.Unauthorized);
            CheckClaims(jwt, identity, userInfo, profile);

            if (first is null) _initial.Add(key, new Tokens(access, refresh!, jwt.Subject, jwt.ValidTo));
            else _refreshed.Add(key, access);
        }
        finally { _gate.Release(); }
    }

    private async Task<JsonWebToken> ValidateIdAsync(string id, string subject)
    {
        var keys = metadata.SigningKeys;
        if (!keys.Any(k => k.KeyId == new JsonWebToken(id).Kid))
        {
            var jwks = new JsonWebKeySet(await http.GetStringAsync(metadata.JwksUri));
            keys = jwks.GetSigningKeys();
        }
        var idResult = await new JsonWebTokenHandler().ValidateTokenAsync(id, new TokenValidationParameters
        {
            ValidIssuer = fixture.Issuer, ValidAudience = Client, IssuerSigningKeys = keys,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256], ClockSkew = TimeSpan.Zero
        });
        Require(idResult.IsValid, "Invalid ID token");
        var identity = (JsonWebToken)idResult.SecurityToken;
        Require(identity.Subject == subject && identity.Audiences.SequenceEqual([Client]), "ID token subject or audience");

        return identity;
    }

    private static void CheckClaims(JsonWebToken jwt, JsonWebToken identity, JsonElement userInfo,
        JsonElement profile)
    {
        Require(profile.GetProperty("subject").GetString() == "local-" + jwt.Subject &&
                userInfo.GetProperty("sub").GetString() == jwt.Subject &&
                userInfo.GetProperty("id").GetString() == jwt.Subject, "UserInfo or bearer subject mismatch");

        var groups = Strings(profile.GetProperty("groups"));
        var scopes = jwt.GetPayloadValue<string>("scope").Split(' ');
        Require(scopes.ToHashSet().SetEquals(["openid", "profile", "email", "groups"]), "Unexpected granted scopes");
        var payload = Payload(jwt);
        var idPayload = Payload(identity);
        // In 0.38.3, groups_iter() splits an empty string for the access token.
        // The ID token and UserInfo use get_groups(), which returns an empty list.
        CheckGroups(payload, groups.Length == 0 ? [""] : groups);
        CheckGroups(idPayload, groups);
        CheckGroups(userInfo, groups);
        Require(profile.GetProperty("username").GetString() == userInfo.GetProperty("preferred_username").GetString(),
            "Profile enrichment failed");
        var email = profile.GetProperty("email").GetString();
        Require(!string.IsNullOrEmpty(email) && new[] { payload, idPayload, userInfo }
                .All(claims => claims.GetProperty("email").GetString() == email), "Email mismatch");
        Require(payload.GetProperty("typ").GetString() == "Bearer" && idPayload.GetProperty("typ").GetString() == "Id"
                && jwt.GetPayloadValue<string>("azp") == Client && identity.GetPayloadValue<string>("azp") == Client,
            "Token purpose or authorized party mismatch");
        Require(!payload.TryGetProperty("preferred_username", out _) &&
                !payload.TryGetProperty("name", out _) &&
                idPayload.GetProperty("preferred_username").GetString() == userInfo.GetProperty("preferred_username").GetString() &&
                idPayload.GetProperty("name").GetString() == userInfo.GetProperty("name").GetString(),
            "Unexpected profile claim mapping");
    }

    private static void CheckGroups(JsonElement claims, string[] expected)
    {
        Require(claims.TryGetProperty("groups", out var values), "Group claim presence differs from scope");
        Require(Strings(values).SequenceEqual(expected), "Unexpected group array");
    }

    public async Task CheckExpiryAsync()
    {
        Require(_initial.Count == 3 && _refreshed.Count == 3, "Expected three independent logins and rotations");
        var first = _initial.Values.MinBy(t => t.Expires)!;
        var wait = first.Expires.AddSeconds(1) - DateTime.UtcNow;
        if (wait > TimeSpan.Zero) await Task.Delay(wait);
        await GetAsync(fixture.Origin + "/api/auth/me", first.Access, HttpStatusCode.Unauthorized);
    }

    private static string[] Strings(JsonElement array) =>
        array.EnumerateArray().Select(v => v.GetString()!).Order(StringComparer.Ordinal).ToArray();

    private static JsonElement Payload(JsonWebToken token) =>
        JsonSerializer.Deserialize<JsonElement>(Base64UrlEncoder.DecodeBytes(token.EncodedPayload));

    private async Task<JsonElement> GetAsync(string url, string token, HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new("Bearer", token);
        using var response = await http.SendAsync(request);
        Require(response.StatusCode == expected, $"Expected {expected} from {new Uri(url).AbsolutePath}, got {response.StatusCode}");
        return expected == HttpStatusCode.OK ? await response.Content.ReadFromJsonAsync<JsonElement>() : default;
    }
}
