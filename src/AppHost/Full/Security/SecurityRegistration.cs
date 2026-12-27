using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using NodaTime;
using NodaTime.Serialization.SystemTextJson;
using Scalar.AspNetCore;
using Shared.Auth;
using Shared.Backups;
using Shared.LiveChat;
using Shared.Secrets;
using Shared.Storage;
using System.Text.Json.Serialization;
using WebAPI.Auth;
using WebAPI.Features.BackgroundJobs;
using WebAPI.Features.Backups;
using WebAPI.Features.Downloads;
using WebAPI.Features.Media;
using WebAPI.Features.Media.Casting;

using Shared.Deployment;
using Microsoft.Extensions.Hosting;
using System.Security.Cryptography;
using System.Text;
using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;

namespace FrostStream.Full.Security;
public static class SecurityRegistration
{
    public static IHostApplicationBuilder AddFullSecurity(this IHostApplicationBuilder builder)
    {
        if (DeploymentOptions.FromConfiguration(builder.Configuration).Mode != DeploymentMode.Full)
            throw new InvalidOperationException("Full security requires Deployment:Mode=Full.");
        var authOptions = builder.Configuration
            .GetSection(FrostStreamAuthOptions.SectionName)
            .Get<FrostStreamAuthOptions>() ?? new FrostStreamAuthOptions();
        WebApiHardening.ValidateStartup(authOptions, builder.Environment.IsProduction());
        var fga = builder.Configuration.GetSection(OpenFgaOptions.SectionName).Get<OpenFgaOptions>() ?? new();
        if (!Uri.TryCreate(fga.Endpoint, UriKind.Absolute, out var endpoint) || (endpoint.Scheme != "http" && endpoint.Scheme != "https"))
            throw new InvalidOperationException("OpenFga:Endpoint must be an absolute HTTP(S) URI for Full.");
        if (!fga.AutoProvision && (string.IsNullOrWhiteSpace(fga.StoreId) || string.IsNullOrWhiteSpace(fga.AuthorizationModelId)))
            throw new InvalidOperationException("OpenFga:StoreId and OpenFga:AuthorizationModelId are required when auto-provisioning is disabled.");
        EndpointCatalogValidator.Validate(typeof(WebAPI.WebAPIModule).Assembly, typeof(SecurityRegistration).Assembly);
        if (!builder.Services.TryAddModule(typeof(SecurityRegistration))) return builder;
        builder.Services.Configure<FrostStreamAuthOptions>(builder.Configuration.GetSection(FrostStreamAuthOptions.SectionName));
        builder.Services.Configure<OpenFgaOptions>(builder.Configuration.GetSection(OpenFgaOptions.SectionName));
        builder.Services.Configure<RauthyOptions>(builder.Configuration.GetSection("Rauthy"));
        builder.Services.AddScoped<IIdentityResolver, IdentityResolver>();
        builder.Services.AddScoped<RauthyPrincipalFactory>();
        var dataProtection = builder.Services.AddDataProtection()
            .SetApplicationName("FrostStream.WebAPI.Bff");
        if (!string.IsNullOrWhiteSpace(authOptions.DataProtectionKeysPath))
        {
            Directory.CreateDirectory(authOptions.DataProtectionKeysPath);
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(authOptions.DataProtectionKeysPath));
        }

        // Default scheme is a selector. Explicit, sessionless credentials take precedence over the
        // ambient browser cookie so API and cast clients remain deterministic.
        const string schemeSelector = "FrostStream";
        var authBuilder = builder.Services
            .AddAuthentication(schemeSelector)
            .AddPolicyScheme(schemeSelector, "FrostStream scheme selector", options =>
            {
                options.ForwardDefaultSelector = context =>
                {
                    if (BrowserSettings.From(context) is { Bundled: false })
                        return ProfileAuthentication.Select(context);

                    if (context.Request.Path.StartsWithSegments("/auth/logout", StringComparison.OrdinalIgnoreCase))
                        return BffAuthenticationDefaults.CookieScheme;

                    if (context.Request.Query.ContainsKey(CastTokenDefaults.QueryParameter))
                    {
                        return CastTokenDefaults.Scheme;
                    }

                    if (context.Request.Query.ContainsKey(PodcastTokenDefaults.QueryParameter))
                    {
                        return PodcastTokenDefaults.Scheme;
                    }

                    if (context.Request.Headers.Authorization.ToString()
                        .StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                    {
                        return JwtBearerDefaults.AuthenticationScheme;
                    }

                    if (context.Request.Cookies.ContainsKey(BffAuthenticationDefaults.CookieName))
                    {
                        return BffAuthenticationDefaults.CookieScheme;
                    }

                    return BffAuthenticationDefaults.CookieScheme;
                };
            });
        var authority = authOptions.Authority;
        var audience = authOptions.Audience;
        authBuilder
            .AddJwtBearer(options =>
            {
                options.Authority = authority;
                if (authOptions.LoopbackBackchannel.Length > 0)
                    options.BackchannelHttpHandler = IssuerBackchannel.Create(authOptions);
                options.RequireHttpsMetadata = builder.Configuration.GetValue("Auth:RequireHttpsMetadata", true);
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = authority,
                    ValidateIssuerSigningKey = true,
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    ClockSkew = TimeSpan.Zero,
                    IgnoreTrailingSlashWhenValidatingAudience = false,
                    ValidateAudience = true,
                    ValidAudiences = [audience],
                    NameClaimType = AuthConstants.PreferredUsernameClaim,
                    RoleClaimType = AuthConstants.GroupsClaim
                };
                options.Events.OnTokenValidated = async context =>
                {
                    try
                    {
                        var token = (JsonWebToken)context.SecurityToken;
                        context.Principal = await context.HttpContext.RequestServices
                            .GetRequiredService<RauthyPrincipalFactory>().CreateAsync(
                                (ClaimsIdentity)context.Principal!.Identity!,
                                token.EncodedToken, context.HttpContext.RequestAborted);
                    }
                    catch (Exception failure) when (!context.HttpContext.RequestAborted.IsCancellationRequested)
                    {
                        context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("WebAPI.Bearer")
                            .LogDebug("Bearer verification failed ({Error}).", failure.GetType().Name);
                        context.Fail("Access token or membership could not be verified.");
                    }
                };
            })
            .AddCookie(BffAuthenticationDefaults.CookieScheme, options =>
            {
                options.Cookie.Name = BffAuthenticationDefaults.CookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.IsEssential = true;
                options.Cookie.Path = "/";
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = authOptions.SecureCookies
                    ? CookieSecurePolicy.Always
                    : CookieSecurePolicy.SameAsRequest;
                options.ExpireTimeSpan = TimeSpan.FromDays(authOptions.SessionLifetimeDays);
                options.SlidingExpiration = false;
                options.EventsType = typeof(BffCookieEvents);
            })
            .AddOpenIdConnect(BffAuthenticationDefaults.OpenIdConnectScheme, options =>
            {
                options.Authority = authority;
                if (authOptions.LoopbackBackchannel.Length > 0)
                    options.BackchannelHttpHandler = IssuerBackchannel.Create(authOptions);
                options.RequireHttpsMetadata = authOptions.RequireHttpsMetadata;
                options.ClientId = authOptions.ClientId;
                options.ClientSecret = authOptions.ClientSecret;
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.ResponseMode = OpenIdConnectResponseMode.Query;
                options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
                options.UsePkce = true;
                options.SaveTokens = true;
                options.MapInboundClaims = false;
                options.SignInScheme = BffAuthenticationDefaults.CookieScheme;
                options.CallbackPath = "/auth/callback";
                options.TokenValidationParameters.ValidIssuer = authority;
                options.TokenValidationParameters.ValidAlgorithms = [SecurityAlgorithms.RsaSha256];
                options.TokenValidationParameters.NameClaimType = AuthConstants.PreferredUsernameClaim;
                options.TokenValidationParameters.RoleClaimType = AuthConstants.GroupsClaim;
                options.Scope.Clear();
                foreach (var scope in authOptions.Scopes.Split(' ',
                             StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    options.Scope.Add(scope);
                }

                var transientSecurePolicy = authOptions.SecureCookies
                    ? CookieSecurePolicy.Always
                    : CookieSecurePolicy.SameAsRequest;
                options.CorrelationCookie.SameSite = SameSiteMode.Lax;
                options.CorrelationCookie.SecurePolicy = transientSecurePolicy;
                options.NonceCookie.SameSite = SameSiteMode.Lax;
                options.NonceCookie.SecurePolicy = transientSecurePolicy;
                options.Events = new OpenIdConnectEvents
                {
                    OnRedirectToIdentityProvider = context =>
                    {
                        context.ProtocolMessage.RedirectUri =
                            $"{authOptions.PublicOrigin.TrimEnd('/')}/auth/callback";
                        if (context.ProtocolMessage.IssuerAddress != authority + "oidc/authorize")
                            throw new InvalidOperationException("Unexpected authorization endpoint.");
                        return Task.CompletedTask;
                    },
                    OnTokenValidated = context =>
                    {
                        if (context.SecurityToken.Issuer != authority ||
                            context.Principal?.FindFirst("typ")?.Value != "Id" ||
                            context.Principal.FindFirst("azp")?.Value != authOptions.ClientId)
                            context.Fail("Unexpected OIDC identity.");
                        return Task.CompletedTask;
                    },
                    OnTicketReceived = async context =>
                    {
                        if (BrowserSettings.From(context.HttpContext) is { } current &&
                            (!current.Bundled || context.Properties?.GetString(ProfileAuthentication.EpochClaim) != current.Epoch.ToString()))
                        {
                            context.Fail("Sign-in configuration changed.");
                            return;
                        }
                        var accessToken = context.Properties?.GetTokenValue("access_token");
                        if (string.IsNullOrWhiteSpace(accessToken))
                        {
                            context.Fail("OIDC token response did not contain an access token.");
                            return;
                        }

                        try
                        {
                            var validator = context.HttpContext.RequestServices
                                .GetRequiredService<IAccessTokenValidator>();
                            var subject = context.Principal?.FindFirst("sub")?.Value;
                            if (string.IsNullOrWhiteSpace(subject))
                                throw new SecurityTokenValidationException("Invalid OIDC identity.");
                            var raw = await validator.ValidateAsync(accessToken, subject, context.HttpContext.RequestAborted);
                            context.Principal = await context.HttpContext.RequestServices
                                .GetRequiredService<RauthyPrincipalFactory>()
                                .CreateAsync(raw, accessToken, context.HttpContext.RequestAborted);
                            context.Properties!.IsPersistent = true;
                            context.Properties.ExpiresUtc = DateTimeOffset.UtcNow.AddDays(authOptions.SessionLifetimeDays);
                        }
                        catch (Exception failure) when (!context.HttpContext.RequestAborted.IsCancellationRequested)
                        {
                            context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("WebAPI.Oidc")
                                .LogWarning("Browser sign-in failed ({Error}).", failure.GetType().Name);
                            context.HandleResponse();
                            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        }
                    }
                };
            });

        builder.Services.AddSingleton<NatsBffTicketStore>();
        builder.Services.AddSingleton<IPostConfigureOptions<CookieAuthenticationOptions>, BffCookiePostConfigure>();
        builder.Services.AddScoped<BffCookieEvents>();
        builder.Services.AddScoped<IAccessTokenValidator, AccessTokenValidator>();
        builder.Services.AddScoped<BffSessionRefreshService>();
        HttpMessageHandler ProviderTransport() => authOptions.LoopbackBackchannel.Length > 0
            ? IssuerBackchannel.Create(authOptions)
            : new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false };
        builder.Services.AddHttpClient(BffAuthenticationDefaults.HttpClientName, client =>
                client.Timeout = TimeSpan.FromSeconds(8))
            .RemoveAllLoggers()
            .ConfigurePrimaryHttpMessageHandler(ProviderTransport);

        builder.Services.AddSingleton(sp =>
        {
            var openFgaOptions = sp.GetRequiredService<IOptions<OpenFgaOptions>>().Value;
            return new OpenFgaRuntimeState
            {
                StoreId = NullIfBlank(openFgaOptions.StoreId),
                AuthorizationModelId = NullIfBlank(openFgaOptions.AuthorizationModelId)
            };
        });
        builder.Services.AddHttpClient<OpenFgaAuthorizer>();
        builder.Services.AddScoped<IFrostStreamAuthorizer>(sp => sp.GetRequiredService<OpenFgaAuthorizer>());
        builder.Services.AddHttpClient<OpenFgaTupleWriter>();
        builder.Services.AddScoped<IOpenFgaTupleWriter>(sp => sp.GetRequiredService<OpenFgaTupleWriter>());
        builder.Services.AddHttpClient(OpenFgaProvisioner.HttpClientName);
        builder.Services.AddHostedService<OpenFgaProvisioner>();
        builder.Services.AddHttpClient<OpenFgaBundleManagementService>();
        builder.Services.AddScoped<IBundleManagementService>(sp => sp.GetRequiredService<OpenFgaBundleManagementService>());
        builder.Services.AddHttpClient<OpenFgaAccessPolicyService>();
        builder.Services.AddScoped<IAccessPolicyOpenFgaService>(sp => sp.GetRequiredService<OpenFgaAccessPolicyService>());
        builder.Services.AddHttpClient(RauthyDirectoryService.ClientName, client =>
            {
                client.BaseAddress = new Uri(authority);
                client.Timeout = TimeSpan.FromSeconds(5);
                client.MaxResponseContentBufferSize = 4 * 1024 * 1024;
            })
            .RemoveAllLoggers()
            .ConfigurePrimaryHttpMessageHandler(ProviderTransport);
        builder.Services.AddScoped<RauthyDirectoryService>();
        builder.Services.AddScoped<IDirectoryService>(sp => sp.GetRequiredService<RauthyDirectoryService>());
        builder.Services.AddHostedService<AccessPolicyReconciliationService>();
        builder.Services.AddScoped<IAuthorizationHandler, FrostStreamPermissionHandler>();
        builder.Services.AddScoped<ISessionSynchronizationService, SessionSynchronizationService>();
        builder.Services.AddAuthorization(AuthPolicies.AddFrostStreamPolicies);
        var mediaProcessorStorageToken = builder.Configuration["MediaProcessorStorage:Token"];
        if (string.IsNullOrWhiteSpace(mediaProcessorStorageToken))
            throw new InvalidOperationException("MediaProcessorStorage:Token is required for Full WebAPI storage transfers.");
        var expectedStorageToken = Encoding.UTF8.GetBytes(mediaProcessorStorageToken);
        builder.Services.AddAuthorization(options => options.AddPolicy("MediaProcessorStorage", policy =>
            policy.RequireAssertion(context =>
            {
                var httpContext = context.Resource switch
                {
                    HttpContext requestContext => requestContext,
                    AuthorizationFilterContext filterContext => filterContext.HttpContext,
                    _ => null
                };
                if (httpContext is null) return false;

                var supplied = Encoding.UTF8.GetBytes(httpContext.Request.Headers["X-FrostStream-Service-Token"].ToString());
                return supplied.Length == expectedStorageToken.Length &&
                    CryptographicOperations.FixedTimeEquals(supplied, expectedStorageToken);
            })));
        builder.Services.AddAntiforgery(options =>
        {
            options.Cookie.Name = BffAuthenticationDefaults.AntiforgeryCookieName;
            options.Cookie.HttpOnly = false;
            options.Cookie.IsEssential = true;
            options.Cookie.Path = "/";
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = authOptions.SecureCookies
                ? CookieSecurePolicy.Always
                : CookieSecurePolicy.SameAsRequest;
            options.HeaderName = BffAuthenticationDefaults.AntiforgeryHeaderName;
        });
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, EndpointPolicyProvider>();
        builder.Services.AddScoped<IMediaAccessChecker, MediaAccessChecker>();
        builder.Services.AddSingleton<IApiSecurityPipeline, FullSecurityPipeline>();
        builder.Services.AddControllers().AddApplicationPart(typeof(SecurityRegistration).Assembly);
        return builder;
    }
    private static string? NullIfBlank(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value;
}
