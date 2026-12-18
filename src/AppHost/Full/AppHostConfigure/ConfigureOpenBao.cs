using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace AppHost;

public static class ConfigureOpenBao
{
    public const string DataVolumeName = "openbao-data";
    // /openbao/file is a path the official image owns and fixes up before it drops privileges.
    // Mounting the Raft volume there lets the image handle first-use volume ownership itself.
    public const string DataDirectory = "/openbao/file";
    private const string BootstrapDirectory = "/bootstrap";

    public static IResourceBuilder<ContainerResource> AddOpenBaoBootstrap(
        this IDistributedApplicationBuilder builder,
        IResourceBuilder<ContainerResource> server,
        IResourceBuilder<ParameterResource> token,
        string bootstrapRoot)
    {
        return builder
            .AddContainer("openbao-bootstrap", ContainerImages.OpenBao, ContainerImages.OpenBaoTag)
            .WithEntrypoint("/bin/sh")
            .WithArgs("/bootstrap.sh")
            .WithSetupScript("openbao/bootstrap.sh", "/bootstrap.sh")
            .WithEnvironment("BAO_ADDR", server.GetEndpoint("http"))
            .WithEnvironment("OPENBAO_APP_TOKEN", token)
            // The recovery material belongs on a host bind mount so it can be backed up separately
            // from the Raft volume. During the migration release this container also sees the data
            // volume only to move a pre-existing .bootstrap/init.env out of it and delete the copy.
            .WithPortableBindMount(
                bootstrapRoot,
                "${FROSTSTREAM_OPENBAO_BOOTSTRAP_ROOT:-./openbao-bootstrap}",
                BootstrapDirectory)
            .WithVolume(DataVolumeName, DataDirectory)
            .WaitFor(server);
    }
}
