namespace AppHost;

public sealed record OpenBaoResources(
    IResourceBuilder<ContainerResource> Server,
    IResourceBuilder<ContainerResource>? DevelopmentBootstrap);

public static class OpenBaoResourceExtensions
{
    public static IResourceBuilder<T> WaitForOpenBao<T>(this IResourceBuilder<T> resource, OpenBaoResources openBao)
        where T : IResourceWithWaitSupport
        => openBao.DevelopmentBootstrap is null
            ? resource.WaitFor(openBao.Server)
            : resource.WaitForCompletion(openBao.DevelopmentBootstrap);
}

public static class StartOpenBao
{
    public static OpenBaoResources Start(
        IDistributedApplicationBuilder builder,
        string sharedStorageRoot,
        IResourceBuilder<ParameterResource> token)
    {
        var config = Path.Combine(builder.AppHostDirectory, "configs", "openbao", "openbao.hcl");
        var bootstrapRoot = OpenBaoBootstrapPaths.HostRoot(sharedStorageRoot, builder.AppHostDirectory);

        var server = builder
            .AddContainer("openbao", ContainerImages.OpenBao, ContainerImages.OpenBaoTag)
            .WithHttpEndpoint(port: Ports.OpenBao, targetPort: 8200, name: "http")
            .WithExternalHttpEndpoints()
            .WithEnvironment("OPENBAO_APP_TOKEN", token)
            .WithEnvironment("BAO_ADDR", "http://127.0.0.1:8200")
            .WithArgs("server", "-config=/openbao/openbao.hcl")
            .WithVolume(ConfigureOpenBao.DataVolumeName, ConfigureOpenBao.DataDirectory)
            .WithPortableBindMount(config, "../../AppHost/Full/AppHostFull/configs/openbao/openbao.hcl", "/openbao/openbao.hcl", isReadOnly: true);

        server.PublishAsDockerComposeService((_, service) =>
        {
            service.Healthcheck = new()
            {
                Test = ["CMD", "bao", "status"],
                Interval = "10s",
                Timeout = "5s",
                Retries = 30,
                StartPeriod = "10s"
            };
        });

        var bootstrap = builder.AddOpenBaoBootstrap(server, token, bootstrapRoot);
        return new OpenBaoResources(server, bootstrap);
    }
}
