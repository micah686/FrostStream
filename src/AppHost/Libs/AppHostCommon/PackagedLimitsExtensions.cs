using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace AppHost;

internal static class PackagedLimitsExtensions
{
    internal static IResourceBuilder<T> WithPackagedLimits<T>(
        this IResourceBuilder<T> resource, string memory, string cpus)
        where T : IComputeResource
        => resource.PublishAsDockerComposeService((_, service) =>
        {
            service.Restart = "unless-stopped";
            service.Deploy = new()
            {
                Resources = new()
                {
                    Limits = new() { Memory = memory, Cpus = cpus }
                }
            };
        });
}
