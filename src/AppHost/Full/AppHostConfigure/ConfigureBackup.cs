using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace AppHost;

public static class ConfigureBackup
{
    public static IResourceBuilder<ContainerResource> AddBackupInitialization(
        this IDistributedApplicationBuilder builder, string backupRoot)
    {
        // Set ownership inside the container so archive-push and BackupService share access
        // under the runtime's UID mapping, including existing development repositories.
        return builder
            .AddContainer("backup-init", ContainerImages.Postgres, ContainerImages.PostgresTag)
            .WithEntrypoint("/bin/bash")
            .WithArgs("/initialize.sh")
            .WithSetupScript("backup/initialize.sh", "/initialize.sh")
            .WithPortableBindMount(backupRoot, "${FROSTSTREAM_BACKUP_ROOT:-./backups}", "/backups");
    }
}
