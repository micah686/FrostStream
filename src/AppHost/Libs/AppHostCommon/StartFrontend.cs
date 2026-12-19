using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;

namespace AppHost;

public static class StartFrontend
{
    public static void Wire(IDistributedApplicationBuilder builder,
        IResourceBuilder<DotnetProjectResource> backend,
        string backendEndpointName, bool loopbackOnly = false)
    {
        var sourceRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", ".."));
        var frontend = builder.AddDockerfile("frontend", sourceRoot, "Frontend/Dockerfile")
            .WithHttpEndpoint(port: Ports.Frontend, targetPort: 25000, name: "http")
            .WithExternalHttpEndpoints()
            .WaitFor(backend)
            .WithEnvironment("WEBAPI_UPSTREAM", backend.GetEndpoint(backendEndpointName))
            .WithLocalComposeBuild("localhost/froststream-frontend:latest", "Frontend/Dockerfile")
            .WithPackagedLimits("128m", "1");
        frontend.PublishAsDockerComposeService((_, service) => service.Healthcheck = new()
        {
            Test = ["CMD", "wget", "-qO-", "http://localhost:25000/readyz"],
            Interval = "10s", Timeout = "5s", Retries = 12, StartPeriod = "120s"
        });

        if (loopbackOnly)
            frontend.PublishAsDockerComposeService((_, service) =>
            {
                for (var i = 0; i < service.Ports.Count; i++)
                    service.Ports[i] = "127.0.0.1:" + service.Ports[i];
            });
    }
}
