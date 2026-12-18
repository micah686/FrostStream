using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace AppHost;

public static class ScriptMountExtensions
{
    public static IResourceBuilder<T> WithSetupScript<T>(
        this IResourceBuilder<T> resource, string script, string target)
        where T : ContainerResource
    {
        var path = Path.Combine(resource.ApplicationBuilder.AppHostDirectory, "scripts", script);
        if (!File.Exists(path))
            throw new FileNotFoundException("Missing AppHost setup script.", path);

        return resource.WithPortableBindMount(path,
            $"../../AppHost/Full/AppHostFull/scripts/{script}", target, isReadOnly: true);
    }

    /// <summary>
    /// Bind-mounts <paramref name="hostPath"/> in run mode; in publish mode emits a bind volume
    /// whose source is <paramref name="composeRelativeSource"/>, resolved relative to
    /// docker-compose.yaml. This keeps the compose export machine-portable — no host-specific
    /// path warnings and no <c>*_BINDMOUNT_n</c> .env placeholders. Repo-relative sources are
    /// safe because the artifacts already assume the repo checkout.
    /// </summary>
    public static IResourceBuilder<T> WithPortableBindMount<T>(
        this IResourceBuilder<T> resource,
        string hostPath,
        string composeRelativeSource,
        string target,
        bool isReadOnly = false)
        where T : ContainerResource
    {
        if (resource.ApplicationBuilder.ExecutionContext.IsRunMode)
        {
            return resource.WithBindMount(hostPath, target, isReadOnly);
        }

        // Both edition profiles publish under <edition>/docker-compose.
        // Sources resolve within the standalone refactor tree.
        return resource.PublishAsDockerComposeService((_, service) =>
            service.Volumes.Add(new Aspire.Hosting.Docker.Resources.ServiceNodes.Volume
            {
                Name = target,
                Type = "bind",
                Source = composeRelativeSource,
                Target = target,
                ReadOnly = isReadOnly ? true : null,
            }));
    }
}
