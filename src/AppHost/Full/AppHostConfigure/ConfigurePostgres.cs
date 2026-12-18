using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace AppHost;

public static class ConfigurePostgres
{
    public static IResourceBuilder<ContainerResource> AddPostgresInitialization(
        this IDistributedApplicationBuilder builder,
        IResourceBuilder<PostgresServerResource> server,
        IResourceBuilder<ParameterResource> user,
        IResourceBuilder<ParameterResource> password,
        IResourceBuilder<ParameterResource> dbPassword,
        params IResourceBuilder<PostgresDatabaseResource>[] databases)
    {
        var init = builder.AddContainer("postgres-init", ContainerImages.Postgres, ContainerImages.PostgresTag)
            .WithEntrypoint("/bin/bash")
            .WithArgs("/initialize.sh")
            .WithSetupScript("postgres/initialize.sh", "/initialize.sh")
            .WithEnvironment("PGHOST", server.Resource.Name)
            .WithEnvironment("PGPORT", "5432")
            .WithEnvironment("PGDATABASE", "postgres")
            .WithEnvironment("PGUSER", user)
            .WithEnvironment("PGPASSWORD", password)
            .WithEnvironment("RAUTHY_DB_PASSWORD", dbPassword)
            .WaitFor(server);

        if (builder.ExecutionContext.IsRunMode)
        {
            foreach (var database in databases)
                init.WaitFor(database);
        }

        return init;
    }
}
