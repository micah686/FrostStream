using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace AppHost;

public sealed record PostgresResources(
    IResourceBuilder<ParameterResource> User,
    IResourceBuilder<ParameterResource> Password,
    IResourceBuilder<PostgresServerResource> Server,
    IResourceBuilder<PostgresDatabaseResource> FrostStreamDb,
    IResourceBuilder<PostgresDatabaseResource> RauthyDb,
    IResourceBuilder<PostgresDatabaseResource> OpenFgaDb,
    IResourceBuilder<ContainerResource>? BackupInit,
    IResourceBuilder<ContainerResource>? Init,
    IResourceBuilder<ParameterResource> RauthyPassword);

public static class PostgresInitExtensions
{
    /// <summary>
    /// Wait for database creation and dedicated role setup in both deployment modes.
    /// </summary>
    public static IResourceBuilder<T> WaitForDatabases<T>(
        this IResourceBuilder<T> resource,
        PostgresResources postgres)
        where T : IResourceWithWaitSupport
        => postgres.Init is null ? resource : resource.WaitForCompletion(postgres.Init);
}
