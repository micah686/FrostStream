using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace AppHost;

// Typesense is a typo-tolerant full-text search engine for the metadata schema.
// Treated as a derived projection of Postgres — the volume can be wiped and rebuilt.
public static class StartTypesense
{
    public static IResourceBuilder<ContainerResource> Start(
        IDistributedApplicationBuilder builder,
        IResourceBuilder<ParameterResource> apiKey)
    {

        var dataDirectory = Environment.GetEnvironmentVariable("TYPESENSE_DATA_DIR") ?? "/data";

        return builder
            .AddContainer("typesense", "typesense/typesense", "30.2")
            .WithVolume("typesense-data", dataDirectory)
            .WithEnvironment("TYPESENSE_DATA_DIR", dataDirectory)
            .WithEnvironment("TYPESENSE_API_KEY", apiKey)
            .WithEnvironment("TYPESENSE_ENABLE_CORS", Environment.GetEnvironmentVariable("TYPESENSE_ENABLE_CORS") ?? "false")
            .WithHttpEndpoint(port: Ports.Typesense, targetPort: 8108, name: "http")
            .WithHttpHealthCheck("/health");
    }
}
