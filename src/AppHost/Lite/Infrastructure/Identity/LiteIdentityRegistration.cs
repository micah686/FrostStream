using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Shared.Auth;
using Shared.Deployment;
using WebAPI.Auth;
using WebAPI.Features.Media;
namespace FrostStream.Lite.Infrastructure;
public static class LiteIdentityRegistration
{
    public static IHostApplicationBuilder AddLiteIdentity(this IHostApplicationBuilder builder)
    {
        if (DeploymentOptions.FromConfiguration(builder.Configuration).Mode != DeploymentMode.Lite) throw new InvalidOperationException("Local identity requires Lite.");
        if (!builder.Services.TryAddModule(typeof(LiteIdentityRegistration))) return builder;
        builder.Services.AddAuthentication(AuthConstants.SingleUserScheme)
            .AddPolicyScheme(AuthConstants.SingleUserScheme, null, options => options.ForwardDefaultSelector = ProfileAuthentication.Select);
        builder.Services.AddSingleton<IFrostStreamAuthorizer, AllowAllAuthorizer>();
        builder.Services.AddSingleton<IOpenFgaTupleWriter, NullOpenFgaTupleWriter>();
        builder.Services.AddSingleton<IBundleManagementService, NullBundleManagementService>();
        builder.Services.AddSingleton<IAccessPolicyOpenFgaService, NullAccessPolicyOpenFgaService>();
        builder.Services.AddSingleton<IDirectoryService, NullDirectoryService>();
        builder.Services.AddScoped<ISessionSynchronizationService, SessionSynchronizationService>();
        builder.Services.AddAuthorization(AuthPolicies.AddFrostStreamPolicies);
        builder.Services.AddAntiforgery(options => options.HeaderName = BffAuthenticationDefaults.AntiforgeryHeaderName);
        builder.Services.AddAuthorization(options => options.AddPolicy("MediaProcessorStorage", policy => policy.RequireAssertion(_ => false)));
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, EndpointPolicyProvider>();
        builder.Services.AddSingleton<IAuthorizationHandler, LitePermissionHandler>();
        builder.Services.AddSingleton<IApiSecurityPipeline, LiteSecurityPipeline>();
        builder.Services.AddScoped<IMediaAccessChecker, LiteMediaAccessChecker>();
        builder.Services.AddControllers().AddApplicationPart(typeof(LiteIdentityRegistration).Assembly);
        return builder;
    }
}
