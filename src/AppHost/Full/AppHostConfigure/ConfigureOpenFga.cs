using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace AppHost;

public static class ConfigureOpenFga
{
    public static IResourceBuilder<ContainerResource> WithOpenFgaDatastore(
        this IResourceBuilder<ContainerResource> container, PostgresResources postgres)
        => container
            .WithEnvironment("OPENFGA_DATASTORE_ENGINE", "postgres")
            .WithEnvironment("OPENFGA_DATASTORE_URI", $"postgres://{postgres.User}:{postgres.Password}@postgres:5432/openfgadb?sslmode=disable");

    public static IResourceBuilder<ContainerResource> AddOpenFgaMigration(
        this IDistributedApplicationBuilder builder, PostgresResources postgres)
        => builder
            .AddContainer("openfga-migrate", ContainerImages.OpenFga, ContainerImages.OpenFgaTag)
            .WithArgs("migrate")
            .WithOpenFgaDatastore(postgres)
            .WaitFor(postgres.OpenFgaDb)
            .WaitForDatabases(postgres);
}
