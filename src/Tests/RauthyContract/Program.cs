using System.Security.Claims;
using System.Text.Json;
using FrostStream.Full.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.KeyValueStore;
using Shared.Messaging;
using WebAPI.Auth;
using WebAPI.Features.Auth.Controllers;

try
{
    // The fixture supplies ephemeral credentials via stdin, never the process command line.
    var input = JsonSerializer.Deserialize<Fixture>((await Console.In.ReadLineAsync())!, JsonSerializerOptions.Web)!;
    await RunAsync(input);
    return 0;
}
catch (Exception ex)
{
    Report(ex);
    return 1;
}

static void Report(Exception ex)
{
    // Framework exceptions can contain protocol messages, including whole tokens.
    Console.Error.WriteLine(ex is ContractFailure ? ex.Message : ex.GetType().Name);
    if (ex.InnerException is { } inner) Report(inner);
}

static async Task RunAsync(Fixture fixture)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
    builder.Logging.ClearProviders();
    builder.Configuration.Sources.Clear();
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Auth:Authority"] = fixture.Issuer,
        ["Auth:PublicOrigin"] = fixture.Origin,
        ["Auth:ClientSecret"] = fixture.ClientSecret,
        ["Auth:RequireHttpsMetadata"] = "false",
        ["OpenFga:Endpoint"] = "http://127.0.0.1:1",
        ["MediaProcessorStorage:Token"] = Guid.NewGuid().ToString()
    });

    builder.WebHost.UseUrls(fixture.Origin);
    await using var connection = new NatsConnection(NatsOpts.Default with { Url = fixture.Nats });
    var kv = new NatsKVContext(new NatsJSContext(connection));
    await kv.CreateStoreAsync(new NatsKVConfig(AuthSessionsTopology.BucketNameValue)
        { Storage = NatsKVStorageType.Memory });
    builder.Services.AddSingleton<INatsKVContext>(kv);

    // Only the provider boundary is under test. Do not contact application services or
    // persist a user from a synthetic sign-in. Keep the real cookie, KV and refresh code.
    builder.AddFullSecurity();
    builder.Services.RemoveApplicationDependencies();
    builder.Services.AddSingleton<ISessionSynchronizationService, NoUserWrites>();
    builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
    builder.Services.AddControllers().AddApplicationPart(typeof(AuthController).Assembly);
    builder.Services.PostConfigure<OpenIdConnectOptions>(BffAuthenticationDefaults.OpenIdConnectScheme, options =>
    {
        // The current production startup guard requires offline_access. Exercise the
        // candidate wire contract without changing that guard or the shipped defaults.
        options.Scope.Remove("offline_access");
        options.ResponseMode = OpenIdConnectResponseMode.Query;
        options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
        options.TokenValidationParameters.ValidAlgorithms = [SecurityAlgorithms.RsaSha256];
        var original = options.Events.OnRedirectToIdentityProvider;
        options.Events.OnRedirectToIdentityProvider = async context =>
        {
            await original(context);
            if (context.Request.Query.ContainsKey("omitGroups"))
            {
                context.Properties.Items["omitGroups"] = "1";
                context.ProtocolMessage.Scope = "openid profile email";
            }
        };
        options.Events.OnAuthorizationCodeReceived = context =>
        {
            var exchange = context.TokenEndpointRequest;
            if (exchange?.ClientId != "froststream-bff" || exchange.ClientSecret != fixture.ClientSecret ||
                string.IsNullOrEmpty(exchange.GetParameter("code_verifier")))
                throw new ContractFailure("Expected client_secret_post and a PKCE verifier");
            return Task.CompletedTask;
        };
    });
    builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
    {
        var validation = options.TokenValidationParameters;
        validation.ValidAudiences = ["froststream-api"];
        validation.ValidIssuer = fixture.Issuer;
        validation.ValidAlgorithms = [SecurityAlgorithms.RsaSha256];
        validation.ClockSkew = TimeSpan.Zero;
        options.Events.OnTokenValidated = context =>
        {
            if (context.Principal?.FindFirst("typ")?.Value != "Bearer" ||
                context.Principal.FindFirst("azp")?.Value != "froststream-bff" ||
                string.IsNullOrEmpty(context.Principal.FindFirst("sub")?.Value))
                context.Fail("Unexpected access-token claims");
            return Task.CompletedTask;
        };
    });

    await using var app = builder.Build();
    var oidc = app.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
        .Get(BffAuthenticationDefaults.OpenIdConnectScheme);
    var discovery = await oidc.ConfigurationManager!.GetConfigurationAsync(CancellationToken.None);
    using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
    var contract = new ProviderContract(fixture, discovery, http);
    contract.CheckDiscovery();

    app.Use(async (context, next) =>
    {
        if (context.Request.Path.Value is not ("/" or "/auth/login" or "/auth/logout" or "/auth/callback"
            or "/api/auth/me" or "/api/auth/csrf"))
        {
            context.Response.StatusCode = 404;
            return;
        }
        try { await next(); }
        catch (Exception ex)
        {
            Report(ex);
            context.Response.StatusCode = 500;
        }
    });
    app.UseAuthentication();
    app.UseMiddleware<CsrfProtectionMiddleware>();
    app.UseAuthorization();
    app.Use(async (context, next) =>
    {
        if (context.Request.Path == "/api/auth/me" && !context.Request.Headers.ContainsKey("Authorization"))
        {
            var cookie = await context.AuthenticateAsync(BffAuthenticationDefaults.CookieScheme);
            if (cookie.Succeeded) await contract.CheckSessionAsync(cookie.Properties!);
        }
        await next();
    });
    app.MapControllers();
    app.MapGet("/", () => "Contract test").AllowAnonymous();
    await app.StartAsync();
    Console.WriteLine("ready");
    if (await Console.In.ReadLineAsync() != "finish") throw new ContractFailure("Run interrupted");
    await contract.CheckExpiryAsync();
}

sealed record Fixture(string Origin, string Issuer, string ClientSecret, string Nats);

sealed class NoUserWrites : ISessionSynchronizationService
{
    public Task<SessionSynchronizationResult> SynchronizeAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
        => Task.FromResult(new SessionSynchronizationResult(true, Guid.Empty, principal.FindFirst("sub")!.Value, "", []));
}

static class TestServices
{
    public static void RemoveApplicationDependencies(this IServiceCollection services)
    {
        foreach (var service in services.Where(s => s.ImplementationType == typeof(OpenFgaProvisioner) ||
                                                   s.ImplementationType == typeof(AccessPolicyReconciliationService) ||
                                                   s.ImplementationType == typeof(WebAPI.Features.Media.MediaAccessChecker) ||
                                                   s.ImplementationType == typeof(SessionSynchronizationService)).ToArray())
            services.Remove(service);
    }
}
