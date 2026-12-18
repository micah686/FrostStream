using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using FrostStream.ApplicationContracts;
using IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Shared.Auth;
using Shared.Messaging;
using Shared.Secrets;
using Shouldly;
using TUnit.Core;
using WebAPI.Auth;
using WebAPI.Features.Auth.Controllers;

namespace IntegrationTests.Auth;

/// <summary>
/// Drives the full multi-user HTTP request pipeline (real <c>JwtBearer</c> authentication → claims →
/// dynamic <see cref="EndpointPolicyProvider"/> → <see cref="FrostStreamPermissionHandler"/> → a real
/// OpenFGA <c>invoke</c> check) end-to-end through <see cref="WebApplicationFactory{TEntryPoint}"/>.
///
/// Tokens are self-issued RS256 JWTs validated against a test signing key the factory injects into
/// <see cref="JwtBearerOptions"/> — no Rauthy instance is required. Authorization runs against a
/// real OpenFGA testcontainer (provisioned by the production <see cref="OpenFgaProvisioner"/> via the
/// shared <see cref="OpenFgaStackFixture"/>); deny/allow is driven by writing real group tuples.
/// </summary>
public class MultiUserHttpAuthTests
{
    private static readonly OpenFgaStackFixture Fixture = new();
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static MultiUserWebApiFactory? _factory;

    static MultiUserHttpAuthTests()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            _factory?.Dispose();
            Fixture.DisposeAsync().AsTask().GetAwaiter().GetResult();
        };
    }

    [Before(Test)]
    public async Task SetupAsync()
    {
        await Gate.WaitAsync();
        await Fixture.InitializeAsync();
        _factory ??= new MultiUserWebApiFactory(Fixture.Endpoint, Fixture.StoreId, Fixture.ModelId);
    }

    [After(Test)]
    public void Release() => Gate.Release();

    [Test]
    public async Task Anonymous_Request_To_A_Protected_Route_Is_401()
    {
        using var client = _factory!.CreateClient();

        var response = await client.GetAsync("/api/metadata");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task Authenticated_But_Ungranted_Subject_Is_403()
    {
        using var client = _factory!.CreateClient();
        // A valid token whose subject has no OpenFGA grant of any kind.
        Authorize(client, _factory.Tokens.Issue($"nobody{Guid.NewGuid():N}"));

        var response = await client.GetAsync("/api/metadata");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Test]
    public async Task Subject_In_The_Admins_Group_Is_200()
    {
        var subject = $"admin{Guid.NewGuid():N}";

        using var client = _factory!.CreateClient();
        Authorize(client, _factory.Tokens.Issue(subject, OpenFgaStackFixture.AdminGroup));

        var response = await client.GetAsync("/api/metadata");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task Explicit_Bearer_Token_Wins_Over_A_Stale_Browser_Cookie()
    {
        var subject = $"admin{Guid.NewGuid():N}";

        using var client = _factory!.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", $"{BffAuthenticationDefaults.CookieName}=stale-session");
        Authorize(client, _factory.Tokens.Issue(subject, OpenFgaStackFixture.AdminGroup));

        var response = await client.GetAsync("/api/metadata");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task Auth_Config_Is_Anonymous_And_Reports_Multi_User_Mode()
    {
        using var client = _factory!.CreateClient();

        var response = await client.GetAsync("/api/auth/config");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<AuthConfigResponse>();
        body.ShouldNotBeNull();
        body!.Mode.ShouldBe("multi-user");
    }

    [Test]
    public async Task Liveness_Endpoint_Is_Anonymous()
    {
        using var client = _factory!.CreateClient();

        var response = await client.GetAsync("/alive");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task Same_Bearer_Loses_Access_After_Demotion()
    {
        var subject = Guid.NewGuid().ToString("N");
        using var client = _factory!.CreateClient();
        Authorize(client, _factory.Tokens.Issue(subject, "admins"));
        (await client.GetAsync("/api/metadata")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Fixture.CanInvokeAsync("local-" + subject, EndpointIds.AccessControlCatalog)).ShouldBeTrue();
        _factory.Tokens.Demote(subject);
        (await client.GetAsync("/api/metadata")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await Fixture.CanInvokeAsync("local-" + subject, EndpointIds.AccessControlCatalog)).ShouldBeFalse();
    }

    [Test]
    [Arguments("issuer")]
    [Arguments("audience")]
    [Arguments("signature")]
    [Arguments("subject")]
    [Arguments("expired")]
    [Arguments("purpose")]
    [Arguments("client")]
    [Arguments("userinfo")]
    [Arguments("membership")]
    [Arguments("disabled")]
    public async Task Rejects_Invalid_Identity_Before_Granting_Access(string fault)
    {
        using var client = _factory!.CreateClient();
        Authorize(client, _factory.Tokens.IssueInvalid(fault));
        (await client.GetAsync("/api/metadata")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await Fixture.CanInvokeAsync("local-" + fault, EndpointIds.AccessControlCatalog)).ShouldBeFalse();
    }

    private static void Authorize(HttpClient client, string token)
        => client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
}

/// <summary>
/// Hosts <see cref="global::FrostStream.Full.WebAPI.Program"/> in multi-user mode pointed at the live OpenFGA store,
/// swaps NATS/secrets for in-process fakes, and validates RS256 tokens against an injected test key.
/// </summary>
internal sealed class MultiUserWebApiFactory(string openFgaEndpoint, string storeId, string modelId)
    : WebApplicationFactory<global::FrostStream.Full.WebAPI.Program>
{
    public TestTokenIssuer Tokens { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        // A non-blank authority is required by Program; the test token issuer overrides JwtBearer so
        // the authority is never actually contacted.
        builder.UseSetting("Auth:Authority", "https://identity.test/auth/v1/");
        builder.UseSetting("Auth:PublicOrigin", "https://frontend.test");
        builder.UseSetting("Auth:PublicAuthority", "https://identity.test/auth/v1/");
        builder.UseSetting("Auth:ClientId", "froststream-bff");
        builder.UseSetting("Auth:ClientSecret", "integration-test-secret");
        builder.UseSetting("MediaProcessorStorage:Token", "integration-test-storage-token");
        builder.UseSetting("Auth:Scopes", "openid profile email groups");
        builder.UseSetting("Auth:Audience", TestTokenIssuer.Audience);
        builder.UseSetting("Auth:RequireHttpsMetadata", "false");

        // Point the real OpenFgaAuthorizer at the provisioned testcontainer store; disable the
        // in-app provisioner (the fixture already provisioned the store/model/tuples).
        builder.UseSetting("OpenFga:Endpoint", openFgaEndpoint);
        builder.UseSetting("OpenFga:StoreId", storeId);
        builder.UseSetting("OpenFga:AuthorizationModelId", modelId);
        builder.UseSetting("OpenFga:AutoProvision", "false");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IHostedService>();
            services.RemoveAll<IMessageBus>();
            services.RemoveAll<ISecretStore>();

            services.AddSingleton<IMessageBus>(new MetadataStubBus());
            services.AddSingleton<ISecretStore>(new InMemorySecretStore());

            // Validate tokens against the test signing key instead of fetching Rauthy's JWKS.
            Tokens.Register(services);
        });
    }
}

/// <summary>Mints and validates RS256 access tokens with an ephemeral in-test RSA key.</summary>
internal sealed class TestTokenIssuer
{
    public const string Audience = "froststream-api";

    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "froststream-test-key" };

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string[]> _groups = new();
    public void Demote(string subject) => _groups[subject] = [];

    public void Register(IServiceCollection services)
    {
        services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, Configure);
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new RauthyOptions { DirectoryApiKey = "test$key" }));
        services.AddHttpClient(RauthyDirectoryService.ClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new ProviderHandler(_groups));
    }

    private sealed class ProviderHandler(IReadOnlyDictionary<string, string[]> memberships) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var info = request.RequestUri!.AbsolutePath.EndsWith("/userinfo", StringComparison.Ordinal);
            var subject = info
                ? new JwtSecurityTokenHandler().ReadJwtToken(request.Headers.Authorization!.Parameter).Subject
                : request.RequestUri.Segments.Last();
            if (!info && request.Headers.Authorization?.ToString() != "API-Key test$key")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    id = subject, sub = subject == "userinfo" ? "another" : subject, enabled = subject != "disabled",
                    groups = subject == "membership" ? null : memberships[subject],
                    name = "Test", email = "test@example.test"
                })
            });
        }
    }

    private void Configure(JwtBearerOptions options)
    {
        options.RequireHttpsMetadata = false;
        // A static configuration short-circuits the metadata/JWKS fetch entirely.
        options.Configuration = new OpenIdConnectConfiguration();
        options.Configuration.SigningKeys.Add(_key);

        var parameters = options.TokenValidationParameters;
        parameters.ValidateIssuer = true;
        parameters.ValidateIssuerSigningKey = true;
        parameters.IssuerSigningKey = _key;
        // Audience validation (ValidAudiences) is configured by Program and left intact.
    }

    public string Issue(string subject, params string[] groups) => Sign(subject, groups, null);

    public string IssueInvalid(string fault) => Sign(fault, ["admins"], fault);

    private string Sign(string subject, string[] groups, string? fault)
    {
        _groups[subject] = groups;
        var claims = new List<Claim>
        {
            new("typ", fault == "purpose" ? "Id" : "Bearer"),
            new("azp", fault == "client" ? "other-client" : "froststream-bff"),
            new("roles", "admins") // Even the ungranted fixture user has this provider role.
        };
        if (fault != "subject") claims.Add(new(AuthConstants.SubjectClaim, subject));
        claims.AddRange(groups.Select(group => new Claim(AuthConstants.GroupsClaim, group)));

        var token = new JwtSecurityToken(
            issuer: fault == "issuer" ? "https://identity.test/application/o/froststream/" : "https://identity.test/auth/v1/",
            audience: fault == "audience" ? "froststream-bff" : Audience,
            claims: claims,
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: fault == "expired" ? DateTime.UtcNow.AddSeconds(-1) : DateTime.UtcNow.AddMinutes(10),
            signingCredentials: new SigningCredentials(_key, SecurityAlgorithms.RsaSha256));

        var encoded = new JwtSecurityTokenHandler().WriteToken(token);
        if (fault != "signature") return encoded;
        var index = encoded.LastIndexOf('.') + 1;
        return encoded[..index] + (encoded[index] == 'A' ? 'B' : 'A') + encoded[(index + 1)..];
    }
}

/// <summary>
/// In-process responses for identity binding, local user upsert and metadata queries.
/// </summary>
internal sealed class MetadataStubBus : IMessageBus
{
    public Task PublishAsync<T>(string subject, T message, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task PublishAsync<T>(string subject, T message, MessageHeaders? headers, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task<ISubscription> SubscribeAsync<T>(
        string subject,
        Func<IMessageContext<T>, Task> handler,
        string? queueGroup = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult<ISubscription>(new NoopSubscription());

    public Task<TResponse?> RequestAsync<TRequest, TResponse>(
        string subject,
        TRequest request,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (request is ResolveIdentityRequest identity)
            return Task.FromResult((TResponse?)(object)new IdentityResponse("local-" + identity.ExternalSubject));
        if (request is UserSessionUpsertRequestMessage)
            return Task.FromResult((TResponse?)(object)new UserSessionUpsertResponseMessage { Success = true, UserId = Guid.NewGuid() });
        if (subject == MetadataSubjects.List)
        {
            return Task.FromResult((TResponse?)(object)new MetadataListResponseMessage
            {
                Success = true,
                Items = [],
                Page = 1,
                TotalCount = 0,
                HasMore = false
            });
        }

        return Task.FromResult<TResponse?>(default);
    }

    private sealed class NoopSubscription : ISubscription
    {
        public Guid Id { get; } = Guid.NewGuid();

        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
