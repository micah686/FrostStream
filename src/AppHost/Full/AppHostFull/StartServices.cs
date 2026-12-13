using Aspire.Hosting.Dotnet;

namespace AppHost;

public static class StartServices
{
    // Container-side path the shared storage directory is bind-mounted to in publish mode.
    // Run mode runs services directly on the host, so they get the host directory instead;
    // the host path is not absolute inside a Linux container and would fail storage checks.
    private const string ContainerStorageRoot = "/data";

    public static void Wire(
        IDistributedApplicationBuilder builder,
        AppHostHardeningOptions hardening,
        string sharedStorageRoot,
        IResourceBuilder<NatsServerResource> nats,
        PostgresResources postgres,
        OpenBaoResources openBaoResources,
        IResourceBuilder<ParameterResource> openBaoToken,
        IResourceBuilder<ParameterResource> mediaProcessorStorageToken,
        IResourceBuilder<ContainerResource> typesense,
        IResourceBuilder<ParameterResource> typesenseApiKey,
        AuthentikResources authentik,
        OpenFgaResources openFga,
        IResourceBuilder<ContainerResource> potProvider,
        IResourceBuilder<ContainerResource> backupService,
        IResourceBuilder<ParameterResource> backupApiToken,
        ClickHouseResources clickHouse)
    {
        var openBao = openBaoResources.Server;
        var webApiEndpointName = hardening.EnableHttps ? "https" : "http";
        var databridge = WireDataBridge(builder, hardening, sharedStorageRoot, nats, postgres, openBaoResources, openBaoToken, typesense, typesenseApiKey, potProvider, clickHouse);
        var webapi = WireWebApi(builder, hardening, sharedStorageRoot, nats, databridge, openBaoResources, openBaoToken, mediaProcessorStorageToken, authentik, openFga, backupService, backupApiToken, webApiEndpointName, clickHouse);
        WireWorker(builder, hardening, sharedStorageRoot, nats, openBaoResources, openBaoToken, clickHouse);
        WireMediaProcessor(builder, nats, databridge, webapi, webApiEndpointName, mediaProcessorStorageToken);
        WireScheduler(builder, nats, databridge, backupService, backupApiToken);
        //WireAuthTester(builder, hardening, webapi, authentik, webApiEndpointName);
        StartFrontend.Wire(builder, webapi, webApiEndpointName);
    }

    private static IResourceBuilder<DotnetProjectResource> WireDataBridge(
        IDistributedApplicationBuilder builder,
        AppHostHardeningOptions hardening,
        string sharedStorageRoot,
        IResourceBuilder<NatsServerResource> nats,
        PostgresResources postgres,
        OpenBaoResources openBaoResources,
        IResourceBuilder<ParameterResource> openBaoToken,
        IResourceBuilder<ContainerResource> typesense,
        IResourceBuilder<ParameterResource> typesenseApiKey,
        IResourceBuilder<ContainerResource> potProvider,
        ClickHouseResources clickHouse)
    {
        var openBao = openBaoResources.Server;
        var databridge = builder.AddDotnetProject("databridge", "../Hosts/DataBridge/DataBridgeHost.csproj")
            .WithReference(postgres.FrostStreamDb).WaitFor(postgres.FrostStreamDb).WaitForDatabases(postgres)
            .WithReference(nats).WaitFor(nats)
            .WithEnvironment("OpenBao__Address", openBao.GetEndpoint("http"))
            .WithEnvironment("OpenBao__Token", openBaoToken)
            .WithEnvironment("Typesense__Url", typesense.GetEndpoint("http"))
            .WithEnvironment("Typesense__ApiKey", typesenseApiKey)
            .WithEnvironment("Search__RebuildOnStartup", Environment.GetEnvironmentVariable("SEARCH_REBUILD_ON_STARTUP") ?? "false")
            .WithEnvironment(ctx => ctx.EnvironmentVariables["FROSTSTREAM_STORAGE_ROOT"] =
                ctx.ExecutionContext.IsRunMode ? sharedStorageRoot : ContainerStorageRoot)
            // POT broker role: answers Worker pot.request messages from the co-located bgutil provider.
            .WithEnvironment("PotBroker__Enabled", "true")
            .WithEnvironment("PotBroker__ProviderUrl", potProvider.GetEndpoint("http"))
            .WaitForOpenBao(openBaoResources)
            .WaitFor(typesense)
            .WaitFor(potProvider)
            .PublishAsDockerFile(c => c
                .WithDockerfile(
                    Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "..")),
                    "AppHost/Full/Hosts/DataBridge/Dockerfile")
                .WithImage("localhost/froststream-databridge", "latest")
                // Named volume (shared by databridge/webapi/worker) instead of a host bind mount
                // so the compose export stays machine-portable.
                .WithVolume("froststream-data", ContainerStorageRoot))
            .WithLocalComposeBuild("localhost/froststream-databridge:latest", "AppHost/Full/Hosts/DataBridge/Dockerfile");

        if (clickHouse is { Server: { } clickHouseServer, HttpEndpoint: { } clickHouseEndpoint, Password: { } clickHousePassword })
        {
            databridge = databridge
                .WithEnvironment("LiveChat__Enabled", "true")
                .WithEnvironment("LiveChat__Url", clickHouseEndpoint)
                .WithEnvironment("LiveChat__Database", StartClickHouse.Database)
                .WithEnvironment("LiveChat__User", StartClickHouse.User)
                .WithEnvironment("LiveChat__Password", clickHousePassword)
                .WaitFor(clickHouseServer);
        }

        return databridge.WithComposeDependencyCondition("openbao", "service_healthy");
    }

    private static IResourceBuilder<DotnetProjectResource> WireWebApi(
        IDistributedApplicationBuilder builder,
        AppHostHardeningOptions hardening,
        string sharedStorageRoot,
        IResourceBuilder<NatsServerResource> nats,
        IResourceBuilder<DotnetProjectResource> databridge,
        OpenBaoResources openBaoResources,
        IResourceBuilder<ParameterResource> openBaoToken,
        IResourceBuilder<ParameterResource> mediaProcessorStorageToken,
        AuthentikResources authentik,
        OpenFgaResources openFga,
        IResourceBuilder<ContainerResource> backupService,
        IResourceBuilder<ParameterResource> backupApiToken,
        string webApiEndpointName,
        ClickHouseResources clickHouse)
    {
        var openBao = openBaoResources.Server;
        // LAN-reachable base URL that cast devices use to fetch media; deployment-specific, so
        // parameterized to land in the compose .env rather than the yaml.
        var castAdvertisedBaseUrl = builder.AddParameter(
            "cast-advertised-base-url",
            Environment.GetEnvironmentVariable("CAST_ADVERTISED_BASE_URL") ?? "",
            publishValueAsDefault: false)
            .AsOptional();
        var publicOrigin = builder.AddParameter(
            "frontend-public-origin",
            FrontendPublicOrigin(),
            publishValueAsDefault: false);
        var publicAuthority = builder.AddParameter(
            "authentik-public-authority",
            FrontendPublicAuthAuthority(),
            publishValueAsDefault: false);

        var webApiUrls = hardening.EnableHttps
            ? $"http://0.0.0.0:{Ports.WebApiHttp};https://0.0.0.0:{Ports.WebApiHttps}"
            : $"http://0.0.0.0:{Ports.WebApiHttp}";

        var webapi = builder.AddDotnetProject("webapi", "../Hosts/WebAPI/WebAPIHost.csproj",
                options => options.LaunchProfileName = webApiEndpointName)
            .WithReference(nats).WaitFor(nats)
            .WaitFor(databridge)
            // Published ASP.NET images default to Production. Keep the WebAPI runtime environment
            // aligned with the AppHost hardening profile so the local HTTP compose profile remains
            // a development deployment while hardened exports enforce production-only checks.
            .WithEnvironment("DOTNET_ENVIRONMENT", hardening.IsProduction ? "Production" : "Development")
            // Run mode only: in publish mode the container binds via the Dockerfile's
            // HTTP_PORTS=8080, and ASPNETCORE_URLS would override that to the host port, leaving
            // the host:8080 port mapping and the frontend's http://webapi:8080 pointing at a dead port.
            .WithEnvironment(ctx =>
            {
                if (ctx.ExecutionContext.IsRunMode)
                {
                    ctx.EnvironmentVariables["ASPNETCORE_URLS"] = webApiUrls;
                }
            })
            .WithEnvironment("OpenBao__Address", openBao.GetEndpoint("http"))
            .WithEnvironment("OpenBao__Token", openBaoToken)
            .WithEnvironment("MediaProcessorStorage__Token", mediaProcessorStorageToken)
            .WithEnvironment(ctx => ctx.EnvironmentVariables["FROSTSTREAM_STORAGE_ROOT"] =
                ctx.ExecutionContext.IsRunMode ? sharedStorageRoot : ContainerStorageRoot)
            .WithEnvironment("Auth__Audience", Environment.GetEnvironmentVariable("AUTHENTIK_API_AUDIENCE") ?? "froststream-api")
            .WithEnvironment("Auth__ClientId", authentik.ClientId)
            .WithEnvironment("Auth__ClientSecret", authentik.ClientSecret)
            .WithEnvironment("Auth__Scopes", Environment.GetEnvironmentVariable("AUTH_SCOPES") ?? "openid profile email groups offline_access")
            .WithEnvironment("Auth__PublicOrigin", publicOrigin)
            .WithEnvironment("Auth__PublicAuthority", publicAuthority)
            .WithEnvironment("Auth__SecureCookies", Environment.GetEnvironmentVariable("AUTH_SECURE_COOKIES") ?? (hardening.EnableHttps ? "true" : "false"))
            .WithEnvironment(ctx => ctx.EnvironmentVariables["Auth__DataProtectionKeysPath"] =
                ctx.ExecutionContext.IsRunMode
                    ? Path.Combine(sharedStorageRoot, "data-protection-keys")
                    : "/data-protection-keys")
            .WithEnvironment("Auth__RequireHttpsMetadata", hardening.RequireHttpsMetadata ? "true" : "false")
            .WithEnvironment("Auth__ExposeOpenApi", Environment.GetEnvironmentVariable("AUTH_EXPOSE_OPENAPI") ?? "false")
            .WithEnvironment("OpenFga__StoreId", Environment.GetEnvironmentVariable("OPENFGA_STORE_ID") ?? "")
            .WithEnvironment("OpenFga__AuthorizationModelId", Environment.GetEnvironmentVariable("OPENFGA_AUTHORIZATION_MODEL_ID") ?? "")
            .WithEnvironment("OpenFga__AutoProvision", Environment.GetEnvironmentVariable("OPENFGA_AUTO_PROVISION") ?? "true")
            .WithEnvironment("OpenFga__BootstrapOwnerSubjects", Environment.GetEnvironmentVariable("OPENFGA_BOOTSTRAP_OWNER_SUB") ?? "")
            .WithEnvironment("Cast__AdvertisedBaseUrl", castAdvertisedBaseUrl)
            // WebAPI only needs the flag: chat queries proxy to DataBridge over NATS.
            .WithEnvironment("LiveChat__Enabled", clickHouse.Server is not null ? "true" : "false")
            .WithEnvironment("BackupService__BaseUrl", backupService.GetEndpoint("http"))
            .WithEnvironment("BackupService__ApiToken", backupApiToken)
            .WaitForOpenBao(openBaoResources)
            .WaitFor(backupService)
            .PublishAsDockerFile(c => c
                .WithDockerfile(
                    Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "..")),
                    "AppHost/Full/Hosts/WebAPI/Dockerfile")
                .WithImage("localhost/froststream-webapi", "latest")
                // Named volume (shared by databridge/webapi/worker) instead of a host bind mount
                // so the compose export stays machine-portable.
                .WithVolume("froststream-data", ContainerStorageRoot)
                .WithVolume("froststream-data-protection-keys", "/data-protection-keys"))
            .WithLocalComposeBuild("localhost/froststream-webapi:latest", "AppHost/Full/Hosts/WebAPI/Dockerfile");

        webapi.WithComposeDependencyCondition("openbao", "service_healthy");
        webapi.WithComposeDependencyCondition("backupservice", "service_healthy");
        webapi.WithComposeDependencyCondition("databridge", "service_started");
        webapi.WithEndpointProxySupport(false);
        var isPublishMode = builder.ExecutionContext.IsPublishMode;
        webapi.WithEndpoint("http", endpoint =>
        {
            endpoint.TargetHost = "0.0.0.0";
            endpoint.IsProxied = false;
            endpoint.IsExternal = true;
            // Publish would default the host port to the container port (8080); pin it. Run
            // mode gets the same port via ASPNETCORE_URLS/the launch profile.
            if (isPublishMode)
            {
                endpoint.Port = Ports.WebApiHttp;
            }
        }, createIfNotExists: false);
        webapi.WithEndpoint("https", endpoint =>
        {
            endpoint.TargetHost = "0.0.0.0";
            endpoint.IsProxied = false;
            // Without EnableHttps the container serves plain HTTP only, so publishing a host
            // mapping for the https endpoint would just expose a dead port.
            endpoint.IsExternal = hardening.EnableHttps;
            if (isPublishMode && hardening.EnableHttps)
            {
                endpoint.Port = Ports.WebApiHttps;
            }
        }, createIfNotExists: false);

        webapi = webapi.WithAuthAuthority("Auth__Authority", authentik);

        webapi = webapi
            .WithEnvironment("OpenFga__Endpoint", openFga.Endpoint)
            .WithEnvironment("Authentik__ApiUrl", authentik.Server.GetEndpoint("http"))
            .WithEnvironment("Authentik__ApiToken", authentik.ApiToken)
            .WaitFor(authentik.Server)
            .WithComposeDependencyCondition("authentik", "service_healthy")
            .WaitFor(openFga.Server);

        if (hardening.EnableFgaAuthenticatedEndpoints)
            webapi = webapi.WithEnvironment("OpenFga__ApiToken", hardening.OpenFgaApiToken);

        return webapi;
    }

    private static void WireWorker(
        IDistributedApplicationBuilder builder,
        AppHostHardeningOptions hardening,
        string sharedStorageRoot,
        IResourceBuilder<NatsServerResource> nats,
        OpenBaoResources openBaoResources,
        IResourceBuilder<ParameterResource> openBaoToken,
        ClickHouseResources clickHouse)
    {
        var openBao = openBaoResources.Server;
        builder.AddDotnetProject("worker", "../Hosts/Worker/WorkerHost.csproj")
            .WithReference(nats).WaitFor(nats)
            .WithEnvironment("OpenBao__Address", openBao.GetEndpoint("http"))
            .WithEnvironment("OpenBao__Token", openBaoToken)
            .WithEnvironment(ctx => ctx.EnvironmentVariables["FROSTSTREAM_STORAGE_ROOT"] =
                ctx.ExecutionContext.IsRunMode ? sharedStorageRoot : ContainerStorageRoot)
            .WithEnvironment("LiveChat__Enabled", clickHouse.Server is not null ? "true" : "false")
            // Start the loopback HTTP→NATS POT shim and inject the bgutil extractor-args. The Worker
            // reaches a provider via the pot-brokers queue group over NATS, not a direct container URL.
            .WithEnvironment("PotProvider__Enabled", "true")
            .WaitForOpenBao(openBaoResources)
            .PublishAsDockerFile(c => c
                .WithDockerfile(
                    Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "..")),
                    "AppHost/Full/Hosts/Worker/Dockerfile")
                .WithImage("localhost/froststream-worker", "latest")
                // Named volume (shared by databridge/webapi/worker) instead of a host bind mount
                // so the compose export stays machine-portable.
                .WithVolume("froststream-data", ContainerStorageRoot))
            .WithLocalComposeBuild("localhost/froststream-worker:latest", "AppHost/Full/Hosts/Worker/Dockerfile")
            .WithComposeDependencyCondition("openbao", "service_healthy");
    }

    private static void WireMediaProcessor(
        IDistributedApplicationBuilder builder,
        IResourceBuilder<NatsServerResource> nats,
        IResourceBuilder<DotnetProjectResource> databridge,
        IResourceBuilder<DotnetProjectResource> webapi,
        string webApiEndpointName,
        IResourceBuilder<ParameterResource> mediaProcessorStorageToken)
    {
        // Rendition claims/completions still go through DataBridge over NATS. Media bytes move
        // through WebAPI's internal HTTP storage endpoints, so MediaProcessor needs neither a
        // storage mount nor OpenBao. ffmpeg/ffprobe come from the container image (publish) or the
        // host PATH (run mode).
        builder.AddDotnetProject("mediaprocessor", "../Hosts/MediaProcessor/MediaProcessorHost.csproj")
            .WithReference(nats).WaitFor(nats)
            .WithEnvironment("MediaProcessor__WebApiBaseUrl", webapi.GetEndpoint(webApiEndpointName))
            .WithEnvironment("MediaProcessor__StorageApiToken", mediaProcessorStorageToken)
            .WaitFor(databridge)
            .WaitFor(webapi)
            .PublishAsDockerFile(c => c
                .WithDockerfile(
                    Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "..")),
                    "AppHost/Full/Hosts/MediaProcessor/Dockerfile")
                .WithImage("localhost/froststream-mediaprocessor", "latest"))
            .WithLocalComposeBuild("localhost/froststream-mediaprocessor:latest", "AppHost/Full/Hosts/MediaProcessor/Dockerfile")
            .WithComposeDependencyCondition("databridge", "service_started")
            .WithComposeDependencyCondition("webapi", "service_started");
    }

    private static void WireScheduler(
        IDistributedApplicationBuilder builder,
        IResourceBuilder<NatsServerResource> nats,
        IResourceBuilder<DotnetProjectResource> databridge,
        IResourceBuilder<ContainerResource> backupService,
        IResourceBuilder<ParameterResource> backupApiToken)
    {
        var scheduler = builder.AddDotnetProject("scheduler", "../Hosts/Scheduler/SchedulerHost.csproj")
            .WithReference(nats).WaitFor(nats)
            .WaitFor(databridge)
            // Scheduled backups dispatch over REST directly to BackupService.
            .WithEnvironment("BackupService__BaseUrl", backupService.GetEndpoint("http"))
            .WithEnvironment("BackupService__ApiToken", backupApiToken)
            .WaitFor(backupService)
            .WithHttpEndpoint(port: Ports.Scheduler, name: "http")
            .WithUrlForEndpoint("http", url =>
            {
                url.Url = "/quartz";
                url.DisplayText = "Quartz";
            })
            .PublishAsDockerFile(c => c
                .WithDockerfile(
                    Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "..")),
                    "AppHost/Full/Hosts/Scheduler/Dockerfile")
                .WithImage("localhost/froststream-scheduler", "latest"))
            .WithLocalComposeBuild("localhost/froststream-scheduler:latest", "AppHost/Full/Hosts/Scheduler/Dockerfile");

        // The Quartz UI is host-facing, so publish a host mapping. The container itself keeps
        // listening on the aspnet default (HTTP_PORTS=8080).
        scheduler.WithEndpoint("http", endpoint =>
        {
            endpoint.IsExternal = true;
            if (builder.ExecutionContext.IsPublishMode)
            {
                endpoint.Port = Ports.Scheduler;
                endpoint.TargetPort = 8080;
            }
        }, createIfNotExists: false);
    }
    
    
    private static string FrontendPublicAuthAuthority()
    {
        return Environment.GetEnvironmentVariable("AUTHENTIK_PUBLIC_AUTHORITY")
               ?? Environment.GetEnvironmentVariable("AUTHENTIK_AUTHORITY")
               ?? $"http://localhost:{Ports.Authentik}/application/o/froststream/";
    }

    private static string FrontendPublicOrigin()
        => (Environment.GetEnvironmentVariable("FRONTEND_PUBLIC_ORIGIN") ?? $"http://localhost:{Ports.Frontend}").TrimEnd('/');

}
