namespace AppHost;

public sealed record OpenFgaResources(
    IResourceBuilder<ContainerResource> Server,
    EndpointReference Endpoint,
    IResourceBuilder<ParameterResource>? ApiToken);

public static class StartOpenFga
{
    public static OpenFgaResources Start(
        IDistributedApplicationBuilder builder,
        PostgresResources postgres,
        AppHostHardeningOptions hardening)
    {
        var skipSetup = builder.ExecutionContext.IsRunMode && File.Exists(Path.Combine(AppContext.BaseDirectory, ".first_run"));
        var migrate = skipSetup ? null : builder.AddOpenFgaMigration(postgres);

        var server = builder
            .AddContainer("openfga", ContainerImages.OpenFga, ContainerImages.OpenFgaTag)
            .WithArgs("run")
            // Internal-only: the compose export keeps this off the host network.
            .WithHttpEndpoint(port: Ports.OpenFga, targetPort: 8080, name: "http")
            .WithOpenFgaDatastore(postgres)
            .WaitFor(postgres.OpenFgaDb);
        
        if (migrate is not null) server.WaitForCompletion(migrate);
        
        IResourceBuilder<ParameterResource>? apiToken = null;
        if (hardening.EnableFgaAuthenticatedEndpoints)
        {
            apiToken = builder.AddParameter("openfga-api-token", hardening.OpenFgaApiToken,
                publishValueAsDefault: false, secret: true);
            server = server
                .WithEnvironment("OPENFGA_AUTHN_METHOD", "preshared")
                .WithEnvironment("OPENFGA_AUTHN_PRESHARED_KEYS", apiToken);
        }

        return new OpenFgaResources(server, server.GetEndpoint("http"), apiToken);
    }
}
