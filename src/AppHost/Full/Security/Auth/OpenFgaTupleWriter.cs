using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace WebAPI.Auth;

public sealed class OpenFgaTupleWriter(
    HttpClient httpClient,
    IOptions<OpenFgaOptions> options,
    OpenFgaRuntimeState state,
    ILogger<OpenFgaTupleWriter> logger) : IOpenFgaTupleWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    private readonly OpenFgaOptions _options = options.Value;

    public async Task SyncUserGroupsAsync(string subject, IReadOnlyCollection<string> groups, CancellationToken cancellationToken = default)
    {
        var storeId = state.StoreId;
        if (string.IsNullOrWhiteSpace(_options.Endpoint) || string.IsNullOrWhiteSpace(storeId))
        {
            throw new InvalidOperationException("OpenFGA is unavailable.");
        }

        var user = $"user:{subject}";
        var desired = groups
            .Where(group => !string.IsNullOrWhiteSpace(group))
            .Where(group =>
            {
                if (BundleManagementValidation.ValidIdRegex().IsMatch(group))
                {
                    return true;
                }

                logger.LogWarning(
                    "Skipping group '{Group}' for {Subject}: not a valid OpenFGA object id (no spaces/`:`/`#`).",
                    group,
                    subject);
                return false;
            })
            .Select(group => $"group:{group}")
            .ToHashSet(StringComparer.Ordinal);

        var existing = await ReadExistingGroupObjectsAsync(storeId, user, cancellationToken);
        var toAdd = desired.Except(existing).ToArray();
        var toDelete = existing.Except(desired).ToArray();
        foreach (var batch in toDelete.Chunk(100))
            await WriteAsync(storeId, "deletes", batch.Select(obj => Tuple(user, obj)), cancellationToken);
        foreach (var batch in toAdd.Chunk(100))
            await WriteAsync(storeId, "writes", batch.Select(obj => Tuple(user, obj)), cancellationToken);

        logger.LogInformation(
            "Synced OpenFGA group tuples for {Subject}: +{Added} -{Removed}.",
            subject,
            toAdd.Length,
            toDelete.Length);
    }

    private async Task<IReadOnlySet<string>> ReadExistingGroupObjectsAsync(string storeId, string user, CancellationToken cancellationToken)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        do
        {
            using var request = NewRequest(HttpMethod.Post, $"/stores/{Uri.EscapeDataString(storeId)}/read");
            var payload = new Dictionary<string, object>
            {
                ["tuple_key"] = Tuple(user, "group:"),
                ["consistency"] = "HIGHER_CONSISTENCY",
                ["page_size"] = 100
            };
            if (!string.IsNullOrEmpty(cursor)) payload["continuation_token"] = cursor;
            request.Content = JsonContent.Create(payload, options: JsonOptions);
            using var response = await httpClient.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            foreach (var tuple in doc.RootElement.GetProperty("tuples").EnumerateArray())
            {
                var value = tuple.GetProperty("key").GetProperty("object").GetString();
                if (value is null || !value.StartsWith("group:", StringComparison.Ordinal))
                    throw new InvalidDataException("Invalid OpenFGA membership.");
                result.Add(value);
            }
            cursor = doc.RootElement.TryGetProperty("continuation_token", out var token) ? token.GetString() : null;
            if (!string.IsNullOrEmpty(cursor) && !seen.Add(cursor))
                throw new InvalidDataException("Repeated OpenFGA cursor.");
        } while (!string.IsNullOrEmpty(cursor));

        return result;
    }

    private async Task WriteAsync(string storeId, string operation, IEnumerable<object> tupleKeys, CancellationToken cancellationToken)
    {
        var payload = new Dictionary<string, object?>
        {
            [operation] = new { tuple_keys = tupleKeys.ToArray() }
        };
        if (!string.IsNullOrWhiteSpace(state.AuthorizationModelId))
        {
            payload["authorization_model_id"] = state.AuthorizationModelId;
        }

        using var request = NewRequest(HttpMethod.Post, $"/stores/{Uri.EscapeDataString(storeId)}/write");
        request.Content = JsonContent.Create(payload, options: JsonOptions);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private static object Tuple(string user, string @object) => new { user, relation = "member", @object };

    private HttpRequestMessage NewRequest(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, $"{_options.Endpoint.TrimEnd('/')}{path}");
        if (!string.IsNullOrWhiteSpace(_options.ApiToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiToken);
        }

        return request;
    }
}
