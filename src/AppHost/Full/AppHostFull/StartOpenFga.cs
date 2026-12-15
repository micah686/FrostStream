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

        var migrate = builder
            .AddContainer("openfga-migrate", "openfga/openfga", "v1.18.0")
            .WithArgs("migrate")
            .WithEnvironment("OPENFGA_DATASTORE_ENGINE", "postgres")
            .WithEnvironment("OPENFGA_DATASTORE_URI", $"postgres://{postgres.User}:{postgres.Password}@postgres:5432/openfgadb?sslmode=disable")
            .WaitFor(postgres.OpenFgaDb)
            .WaitForDatabases(postgres);

        var server = builder
            .AddContainer("openfga", "openfga/openfga", "v1.18.0")
            .WithArgs("run")
            // Internal-only: the compose export keeps this off the host network.
            .WithHttpEndpoint(port: Ports.OpenFga, targetPort: 8080, name: "http")
            .WithEnvironment("OPENFGA_DATASTORE_ENGINE", "postgres")
            .WithEnvironment("OPENFGA_DATASTORE_URI", $"postgres://{postgres.User}:{postgres.Password}@postgres:5432/openfgadb?sslmode=disable")
            .WaitForCompletion(migrate)
            .WaitFor(postgres.OpenFgaDb);
        
        if (Helpers.DevelopmentToolsEnabled)
        {
        var studio = builder
            .AddContainer("openfga-studio", "ghcr.io/prakashm88/openfga-studio", Environment.GetEnvironmentVariable("OPENFGA_STUDIO_IMAGE_TAG") ?? "latest")
            .WithHttpEndpoint(port: Ports.OpenFgaStudio, targetPort: 3000, name: "http")
            .WithExternalHttpEndpoints()
            // Tell Studio not to run its own embedded OpenFGA.
            .WithEnvironment("DISABLE_LOCAL_OPENFGA", "true")
            // Internal container-to-container URL.
            // Use targetPort 8080, not the host-mapped Aspire port 8081.
            .WithEnvironment("OPENFGA_ENDPOINT", "http://openfga:8080")

            .WaitFor(server);
        }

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
