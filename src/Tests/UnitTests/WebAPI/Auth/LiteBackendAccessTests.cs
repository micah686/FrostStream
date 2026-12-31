using FrostStream.Full.Infrastructure;
using FrostStream.Lite.Infrastructure;
using FrostStream.Full.Security;
using System.Security.Claims;
using FrostStream.ApplicationContracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Shared.Deployment;
using Shared.Secrets;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shared.Auth;
using Shouldly;
using WebAPI;
using WebAPI.Auth;
using WebAPI.Features.Media;

namespace UnitTests.WebAPI.Auth;

public sealed class LiteBackendAccessTests
{
    [Test]
    public async Task Lite_Uses_The_Stored_Mode_And_Denies_Anonymous_Policy_Checks()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Configuration["Deployment:Mode"] = "Lite";
        builder.Configuration["Auth:SingleUserMode"] = "false";
        builder.Configuration["Auth:Authority"] = "https://invalid.example";
        builder.AddLiteIdentity();
        builder.AddWebAPIModule();
        builder.Services.RemoveAll<IHostedService>();
        var secrets = Substitute.For<Shared.Secrets.ISecretStore>();
        secrets.ReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((IReadOnlyDictionary<string, string>?)null);
        builder.Services.AddSingleton(secrets);
        await using var app = builder.Build();
        var settings = await app.Services.GetRequiredService<BrowserSettingsStore>().LoadAsync(default);
        settings.Mode.ShouldBe(LoginMode.None);
        settings.Profiles.Single().Subject.ShouldBe(AuthConstants.SingleUserSubject);
        using var scope = app.Services.CreateScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var anonymous = new ClaimsPrincipal();
        (await authorization.AuthorizeAsync(anonymous, null, AuthPolicies.Authenticated)).Succeeded.ShouldBeFalse();
        (await authorization.AuthorizeAsync(anonymous, null, EndpointPolicy.PolicyName("future-endpoint"))).Succeeded.ShouldBeFalse();
        var admin = settings.Principal(settings.Profiles.Single(), app.Services.GetRequiredService<BrowserRoles>());
        (await authorization.AuthorizeAsync(admin, null, new[] { new RolesAuthorizationRequirement(["unlisted-role"]) })).Succeeded.ShouldBeFalse();
        (await authorization.AuthorizeAsync(admin, null, EndpointPolicy.PolicyName(EndpointIds.StorageList))).Succeeded.ShouldBeTrue();
    }

    [Test]
    public async Task Full_Starts_With_Bundled_Oidc_And_Restores_The_Ui_Selection_On_Restart()
    {
        IReadOnlyDictionary<string, string>? document = null;
        var secrets = Substitute.For<ISecretStore>();
        secrets.ReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ => document);
        secrets.When(x => x.WriteAsync(Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>()))
            .Do(call => document = call.ArgAt<IReadOnlyDictionary<string, string>>(1));
        BrowserSettingsStore Create() => new(secrets, new DeploymentOptions(DeploymentMode.Full), new OptionsCache<OpenIdConnectOptions>());
        var initial = Create();
        var bundled = await initial.LoadAsync(default);
        bundled.Bundled.ShouldBeTrue();
        var saved = await initial.SaveAsync(bundled, bundled with { Mode = LoginMode.None }, true, default);
        (await initial.SaveAsync(bundled, bundled, true, default)).ShouldBeNull();
        var restarted = await Create().LoadAsync(default);
        restarted.Mode.ShouldBe(LoginMode.None);
        restarted.Epoch.ShouldBe(saved!.Epoch);
        restarted.Profiles[0].Subject.ShouldBe(bundled.Profiles[0].Subject);
        restarted.Bundled.ShouldBeFalse();
    }

    [Test]
    public async Task Lite_Media_Access_Respects_The_Cast_Token_Scope()
    {
        var checker = new LiteMediaAccessChecker();
        var media = Guid.NewGuid();
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(CastTokenClaims.MediaGuid, media.ToString())]));
        (await checker.CheckWatchAccessAsync(user, media, default)).ShouldBeNull();
        (await checker.CheckWatchAccessAsync(user, Guid.NewGuid(), default))
            .ShouldBeOfType<Microsoft.AspNetCore.Mvc.StatusCodeResult>().StatusCode.ShouldBe(403);
    }

    [Test]
    public async Task Full_Retains_Fallback_Role_And_Resource_Protection()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Configuration["OpenFga:Endpoint"] = "http://localhost:8080";
        builder.Configuration["Auth:Authority"] = "https://identity.example/auth/v1/";
        builder.Configuration["Auth:PublicOrigin"] = "http://localhost";
        builder.Configuration["Auth:ClientSecret"] = "test-secret";
        builder.Configuration["MediaProcessorStorage:Token"] = "test-storage-token";
        builder.AddFullMessaging();
        Shared.Secrets.ServiceCollectionExtensions.AddOpenBaoSecretStore(builder.Services, builder.Configuration);
        builder.AddFullBackupClient();
        builder.AddFullSecurity();
        builder.AddWebAPIModule();
        await using var app = builder.Build();
        using var scope = app.Services.CreateScope();
        var provider = scope.ServiceProvider.GetRequiredService<IAuthorizationPolicyProvider>();
        provider.ShouldBeOfType<EndpointPolicyProvider>();
        scope.ServiceProvider.GetRequiredService<IFrostStreamAuthorizer>().ShouldBeOfType<OpenFgaAuthorizer>();
        scope.ServiceProvider.GetRequiredService<IMediaAccessChecker>().ShouldBeOfType<MediaAccessChecker>();
        var schemes = await scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Authentication.IAuthenticationSchemeProvider>().GetAllSchemesAsync();
        schemes.ShouldContain(s => s.Name == Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme);
        schemes.ShouldContain(s => s.Name == BffAuthenticationDefaults.CookieScheme);
        schemes.ShouldNotContain(s => s.Name == AuthConstants.SingleUserScheme);
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "admins")], "test"));
        (await authorization.AuthorizeAsync(user, null, (await provider.GetFallbackPolicyAsync())!.Requirements)).Succeeded.ShouldBeFalse();
        (await authorization.AuthorizeAsync(user, null, new[] { new RolesAuthorizationRequirement(["unlisted-role"]) })).Succeeded.ShouldBeFalse();
        var checker = new MediaAccessChecker(Substitute.For<IMessageBus>(), NullLogger<MediaAccessChecker>.Instance);
        var scopedUser = new ClaimsPrincipal(new ClaimsIdentity([new Claim(CastTokenClaims.MediaGuid, Guid.NewGuid().ToString())]));
        (await checker.CheckWatchAccessAsync(scopedUser, Guid.NewGuid(), default)).ShouldBeOfType<Microsoft.AspNetCore.Mvc.ObjectResult>().StatusCode.ShouldBe(403);
    }
}
