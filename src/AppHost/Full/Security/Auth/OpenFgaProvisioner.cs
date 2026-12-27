using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Shared.Auth;

namespace WebAPI.Auth;

/// <summary>
/// On startup (multi-user mode) ensures the OpenFGA store, authorization model, and bootstrap
/// tuples exist, then publishes the resolved ids into <see cref="OpenFgaRuntimeState"/> so the
/// authorizer can make checks without manual <c>OPENFGA_STORE_ID</c>/<c>OPENFGA_AUTHORIZATION_MODEL_ID</c>
/// configuration. Explicitly-configured ids are honoured and never overwritten.
/// </summary>
public sealed class OpenFgaProvisioner(
    IHttpClientFactory httpClientFactory,
    IOptions<OpenFgaOptions> options,
    OpenFgaRuntimeState state,
    ILogger<OpenFgaProvisioner> logger) : BackgroundService
{
    public const string HttpClientName = "openfga-provisioner";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    private readonly OpenFgaOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.AutoProvision)
        {
            logger.LogInformation("OpenFGA auto-provisioning disabled; using configured store/model ids.");
            return;
        }

        if (string.IsNullOrWhiteSpace(_options.Endpoint))
        {
            logger.LogWarning("OpenFGA endpoint is not configured; authorization will deny until it is set.");
            return;
        }

        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);

            var storeId = state.StoreId ?? await EnsureStoreAsync(client, stoppingToken);

            var modelId = state.AuthorizationModelId ?? await EnsureModelAsync(client, storeId, stoppingToken);

            await WriteBootstrapTuplesAsync(client, storeId, modelId, stoppingToken);
            state.AuthorizationModelId = modelId;
            state.StoreId = storeId;

            logger.LogInformation("OpenFGA provisioned. Store {StoreId}, model {ModelId}.", storeId, modelId);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host is shutting down.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "OpenFGA provisioning failed; multi-user authorization will deny until resolved.");
        }
    }

    private async Task<string> EnsureStoreAsync(HttpClient client, CancellationToken cancellationToken)
    {
        string? cursor = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        do
        {
            var path = "/stores?page_size=100";
            if (!string.IsNullOrEmpty(cursor))
                path += "&continuation_token=" + Uri.EscapeDataString(cursor);
            using var listRequest = NewRequest(HttpMethod.Get, path);
            using var listResponse = await client.SendAsync(listRequest, cancellationToken);
            listResponse.EnsureSuccessStatusCode();
            await using var stream = await listResponse.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (doc.RootElement.TryGetProperty("stores", out var stores) && stores.ValueKind == JsonValueKind.Array)
            {
                foreach (var store in stores.EnumerateArray())
                {
                    if (store.TryGetProperty("name", out var name) &&
                        string.Equals(name.GetString(), _options.StoreName, StringComparison.Ordinal) &&
                        store.TryGetProperty("id", out var id) &&
                        id.GetString() is { Length: > 0 } storeId)
                    {
                        logger.LogInformation("Found existing OpenFGA store '{StoreName}' ({StoreId}).", _options.StoreName, storeId);
                        return storeId;
                    }
                }
            }
            cursor = doc.RootElement.TryGetProperty("continuation_token", out var token) ? token.GetString() : null;
            if (!string.IsNullOrEmpty(cursor) && !seen.Add(cursor))
                throw new InvalidDataException("Repeated OpenFGA store cursor.");
        } while (!string.IsNullOrEmpty(cursor));

        using var createRequest = NewRequest(HttpMethod.Post, "/stores");
        createRequest.Content = JsonContent.Create(new { name = _options.StoreName });
        using var createResponse = await client.SendAsync(createRequest, cancellationToken);
        createResponse.EnsureSuccessStatusCode();
        var createdId = await ReadStringPropertyAsync(createResponse, "id", cancellationToken)
            ?? throw new InvalidOperationException("OpenFGA store creation returned no id.");
        logger.LogInformation("Created OpenFGA store '{StoreName}' ({StoreId}).", _options.StoreName, createdId);
        return createdId;
    }

    private async Task<string> EnsureModelAsync(HttpClient client, string storeId, CancellationToken cancellationToken)
    {
        var desiredHash = OpenFgaModel.ContentHash;
        var existingModelId = await FindModelByContentHashAsync(
            client,
            storeId,
            desiredHash,
            cancellationToken);
        if (existingModelId is not null)
        {
            logger.LogInformation(
                "Reusing OpenFGA authorization model {ModelId} with content hash {ModelHash}.",
                existingModelId,
                ShortHash(desiredHash));
            return existingModelId;
        }

        using var writeRequest = NewRequest(HttpMethod.Post, $"/stores/{Uri.EscapeDataString(storeId)}/authorization-models");
        writeRequest.Content = new StringContent(OpenFgaModel.Json, Encoding.UTF8, "application/json");
        using var writeResponse = await client.SendAsync(writeRequest, cancellationToken);
        if (!writeResponse.IsSuccessStatusCode)
        {
            var body = await writeResponse.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException($"OpenFGA model write failed ({(int)writeResponse.StatusCode}): {body}");
        }

        var modelId = await ReadStringPropertyAsync(writeResponse, "authorization_model_id", cancellationToken)
            ?? throw new InvalidOperationException("OpenFGA model write returned no id.");
        logger.LogInformation(
            "Wrote OpenFGA authorization model {ModelId} with content hash {ModelHash}.",
            modelId,
            ShortHash(desiredHash));
        return modelId;
    }

    private async Task<string?> FindModelByContentHashAsync(
        HttpClient client,
        string storeId,
        string desiredHash,
        CancellationToken cancellationToken)
    {
        string? continuationToken = null;
        do
        {
            var path = $"/stores/{Uri.EscapeDataString(storeId)}/authorization-models?page_size=100";
            if (!string.IsNullOrEmpty(continuationToken))
            {
                path += $"&continuation_token={Uri.EscapeDataString(continuationToken)}";
            }

            using var request = NewRequest(HttpMethod.Get, path);
            using var response = await client.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (document.RootElement.TryGetProperty("authorization_models", out var models) &&
                models.ValueKind == JsonValueKind.Array)
            {
                foreach (var model in models.EnumerateArray())
                {
                    if (model.TryGetProperty("id", out var id) &&
                        id.GetString() is { Length: > 0 } modelId &&
                        string.Equals(
                            OpenFgaModel.ComputeContentHash(model),
                            desiredHash,
                            StringComparison.Ordinal))
                    {
                        return modelId;
                    }
                }
            }

            continuationToken = document.RootElement.TryGetProperty("continuation_token", out var token)
                ? token.GetString()
                : null;
        }
        while (!string.IsNullOrEmpty(continuationToken));

        return null;
    }

    private async Task WriteBootstrapTuplesAsync(HttpClient client, string storeId, string modelId, CancellationToken cancellationToken)
    {
        var tuples = new List<(string User, string Relation, string Object)>();

        var allBundle = AuthConstants.CapabilityGroupObject(AuthConstants.AllBundle);

        // Seed the endpoint catalog: each endpoint joins its baseline bundle and the `:all` guard
        // bundle. This is generated from the single-source-of-truth registry, not hand-written, so a
        // new endpoint is seeded automatically on the next provision.
        foreach (var endpoint in EndpointCatalog.Endpoints)
        {
            var endpointObject = AuthConstants.EndpointObject(endpoint.Id);
            tuples.Add((AuthConstants.CapabilityGroupObject(endpoint.Bundle), AuthConstants.BundleRelation, endpointObject));
            tuples.Add((allBundle, AuthConstants.BundleRelation, endpointObject));
        }

        // Local viewing profiles get only library and playback endpoints.
        foreach (var endpoint in EndpointCatalog.Endpoints.Where(BrowserRoles.ViewerEndpoint))
            tuples.Add(($"group:{BrowserRoles.Viewers}#member", AuthConstants.InvokeRelation, AuthConstants.EndpointObject(endpoint.Id)));

        // Lock-out guard: the bootstrap admin group is granted the `:all` bundle, so it can always
        // invoke every endpoint — including the runtime bundle-management endpoints.
        tuples.Add(($"group:{_options.BootstrapAdminGroup}#member", AuthConstants.GranteeRelation, allBundle));

        // Named bootstrap owner subjects get the `:all` bundle directly, so a known operator is never
        // locked out even before any group membership is synced.
        foreach (var subject in SplitSubjects(_options.BootstrapOwnerSubjects))
        {
            tuples.Add(($"user:{subject}", AuthConstants.GranteeRelation, allBundle));
        }

        var written = 0;
        foreach (var (user, relation, @object) in tuples)
        {
            if (await WriteTupleAsync(client, storeId, modelId, user, relation, @object, cancellationToken))
            {
                written++;
            }
        }

        logger.LogInformation(
            "OpenFGA bootstrap seeding complete: {Written} new tuple(s) written, {Total} desired ({Endpoints} endpoints across {Bundles} baseline bundles + :all).",
            written,
            tuples.Count,
            EndpointCatalog.Endpoints.Count,
            EndpointCatalog.SeededBundleIds.Count);
    }

    /// <summary>Writes a single tuple idempotently. Returns true when a new tuple was written.</summary>
    private async Task<bool> WriteTupleAsync(
        HttpClient client,
        string storeId,
        string modelId,
        string user,
        string relation,
        string @object,
        CancellationToken cancellationToken)
    {
        using var request = NewRequest(HttpMethod.Post, $"/stores/{Uri.EscapeDataString(storeId)}/write");
        request.Content = JsonContent.Create(new
        {
            authorization_model_id = modelId,
            writes = new { tuple_keys = new[] { new { user, relation, @object } } }
        }, options: JsonOptions);

        using var response = await client.SendAsync(request, cancellationToken);
        if (response.IsSuccessStatusCode)
        {
            logger.LogDebug("Bootstrap tuple written: {Object}#{Relation}@{User}.", @object, relation, user);
            return true;
        }

        // Only an existing tuple is an idempotent success.
        if (response.StatusCode != System.Net.HttpStatusCode.BadRequest ||
            await ReadStringPropertyAsync(response, "code", cancellationToken) != "write_failed_due_to_invalid_input")
            response.EnsureSuccessStatusCode();
        return false;
    }

    private static async Task<string?> ReadStringPropertyAsync(HttpResponseMessage response, string property, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return doc.RootElement.TryGetProperty(property, out var value) ? value.GetString() : null;
    }

    private static IEnumerable<string> SplitSubjects(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string ShortHash(string value)
        => value[..Math.Min(12, value.Length)];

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
