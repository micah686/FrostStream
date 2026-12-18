using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace WebAPI.Auth;

public sealed class RauthyOptions
{
    public string DirectoryApiKey { get; init; } = "";
}

public sealed class RauthyDirectoryService(
    IHttpClientFactory clients,
    IOptions<RauthyOptions> options,
    IIdentityResolver identities,
    ILogger<RauthyDirectoryService> logger) : IDirectoryService
{
    internal const string ClientName = "Rauthy";
    private const int Limit = 10;

    internal sealed record User(string Id, string Email, [property: JsonRequired] bool Enabled,
        string[]? Groups, [property: JsonPropertyName("given_name")] string? Given,
        [property: JsonPropertyName("family_name")] string? Family)
    {
        public string Name => $"{Given} {Family}".Trim() is { Length: > 0 } name ? name : Email;
    }

    private async Task<HttpResponseMessage> GetAsync(string path, CancellationToken ct)
    {
        var key = options.Value.DirectoryApiKey;
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Missing directory credential.");
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("API-Key", key);
        using var http = clients.CreateClient(ClientName);
        return await http.SendAsync(request, ct);
    }

    internal async Task<User> LookupAsync(string id, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(id) || !id.All(char.IsAsciiLetterOrDigit))
            throw new InvalidDataException("Invalid directory identifier.");
        using var response = await GetAsync("users/" + id, ct);
        response.EnsureSuccessStatusCode();
        var user = await response.Content.ReadFromJsonAsync<User>(ct);
        return user?.Id == id ? user : throw new InvalidDataException("Unexpected directory identity.");
    }

    public async Task<IReadOnlyList<DirectoryEntry>> SearchAsync(string granteeType, string query, CancellationToken ct)
    {
        query = query.Trim();
        if (query.Length is < 2 or > 128 || granteeType is not ("user" or "group")) return [];
        var results = new List<DirectoryEntry>();
        try
        {
            if (granteeType == "group")
            {
                using var response = await GetAsync("groups", ct);
                response.EnsureSuccessStatusCode();
                var groups = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
                return groups.EnumerateArray().Select(g => g.GetProperty("name").GetString())
                    .OfType<string>().Where(name => name.Contains(query, StringComparison.OrdinalIgnoreCase)
                        && BundleManagementValidation.GranteeUser("group", name) is not null)
                    .Distinct(StringComparer.Ordinal).Take(Limit).Select(name => new DirectoryEntry("group", name, name)).ToList();
            }

            // 0.38.3 has no free-text search parameter. Small directories return 200,
            // larger directories return 206 with an opaque cursor. Bound work per keystroke.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var path = "users?page_size=100";
            for (var page = 0; page < 10; page++)
            {
                using var response = await GetAsync(path, ct);
                response.EnsureSuccessStatusCode();
                var users = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
                foreach (var entry in users.EnumerateArray())
                {
                    string? Field(string key) => entry.TryGetProperty(key, out var prop) ? prop.GetString() : null;
                    if (!$"{Field("given_name")} {Field("family_name")} {Field("email")}"
                        .Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                    var id = entry.GetProperty("id").GetString()!;
                    if (!seen.Add(id)) continue;
                    var user = await LookupAsync(id, ct);
                    if (user.Enabled)
                        results.Add(new("user", await identities.ResolveAsync(id, ct), user.Name, user.Email));
                    if (results.Count == Limit || seen.Count == 2 * Limit) return results;
                }
                if (response.StatusCode != HttpStatusCode.PartialContent ||
                    !response.Headers.TryGetValues("x-continuation-token", out var tokens) ||
                    tokens.SingleOrDefault() is not { Length: > 0 } token) break;
                path = "users?page_size=100&continuation_token=" + Uri.EscapeDataString(token);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Directory search unavailable ({Error}).", ex.GetType().Name);
            return [];
        }
        return results;
    }

    public async Task<IReadOnlyDictionary<string, string>> ResolveUserNamesAsync(
        IReadOnlyCollection<string> userIds, CancellationToken ct)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var subject in userIds.Distinct(StringComparer.Ordinal))
        {
            try
            {
                var id = await identities.ReverseAsync(subject, ct);
                names[subject] = (await LookupAsync(id, ct)).Name;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogDebug("Grant name unavailable ({Error}).", ex.GetType().Name);
            }
        }
        return names;
    }
}
