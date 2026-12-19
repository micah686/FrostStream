namespace AppHost;

public static class StartPostgres
{
    public static PostgresResources Start(
        IDistributedApplicationBuilder builder,
        string sharedStorageRoot, string identityPassword)
    {
        var user = builder.AddParameter(
            "postgres-user",
            Environment.GetEnvironmentVariable("POSTGRES_USER") ?? "postgres",
            publishValueAsDefault: false);
        var password = builder.AddParameter(
            "postgres-password",
            Environment.GetEnvironmentVariable("POSTGRES_PASSWORD") ?? "postgres",
            publishValueAsDefault: false,
            secret: true);

        var backupRoot = BackupPaths.BackupRoot(sharedStorageRoot);
        Directory.CreateDirectory(backupRoot);

        var skipSetup = builder.ExecutionContext.IsRunMode && File.Exists(Path.Combine(AppContext.BaseDirectory, ".first_run"));
        var backupInit = skipSetup ? null : builder.AddBackupInitialization(backupRoot);

        var postgresConf = Path.Combine(builder.AppHostDirectory, "configs", "postgres", "postgresql.conf");
        var postgresHba = Path.Combine(builder.AppHostDirectory, "configs", "postgres", "pg_hba.conf");
        var pgBackRestConf = Path.Combine(builder.AppHostDirectory, "configs", "pgbackrest", "pgbackrest.conf");
        var imageContext = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", ".."));

        // WithDbGate requires CommunityToolkit.Aspire.Hosting.DbGate and
        // CommunityToolkit.Aspire.Hosting.PostgreSQL.Extensions at the same version.
        var server = builder.AddPostgres("postgres", user, password)
            .WithHostPort(Ports.Postgres)
            // stock postgres + pgbackrest, so archive_command can push WAL into the shared repo.
            .WithDockerfile(imageContext, "AppHost/Full/Infrastructure/PostgresServer/Dockerfile")
            // Explicitly named so the backupservice container can mount the same volume for
            // pgBackRest backup/restore. (Pre-rework installs used an auto-generated name;
            // `podman volume rename` the old volume or start from a fresh database.)
            .WithDataVolume("froststream-postgres-data")
            // Unix-socket volume shared with backupservice: pgBackRest's "local" mode connects
            // to PostgreSQL over the socket.
            .WithVolume("froststream-postgres-socket", "/var/run/postgresql")
            .WithPortableBindMount(postgresConf, "../../AppHost/Full/AppHostFull/configs/postgres/postgresql.conf", "/etc/postgresql/postgresql.conf", isReadOnly: true)
            .WithPortableBindMount(postgresHba, "../../AppHost/Full/AppHostFull/configs/postgres/pg_hba.conf", "/etc/postgresql/pg_hba.conf", isReadOnly: true)
            .WithPortableBindMount(pgBackRestConf, "../../AppHost/Full/AppHostFull/configs/pgbackrest/pgbackrest.conf", "/etc/pgbackrest/pgbackrest.conf", isReadOnly: true)
            .WithPortableBindMount(backupRoot, "${FROSTSTREAM_BACKUP_ROOT:-./backups}", "/backups")
            .WithArgs("-c", "config_file=/etc/postgresql/postgresql.conf")
            .WithPackagedLimits("2g", "2");

        if (backupInit is not null) server.WaitForCompletion(backupInit);

        // The toolkit's DbGate resource never makes it into the compose publish, and its "dbgate"
        // name would collide with the explicit publish-only container below — so run mode only.
        if (builder.ExecutionContext.IsRunMode && Helpers.DevelopmentToolsEnabled)
        {
            server.WithDbGate(dbGate => dbGate.WithHostPort(Ports.DbGate));
        }

        // In run mode Aspire creates the AddDatabase databases itself, but the published compose
        // file has no such mechanism: the postgres image only creates the default POSTGRES_USER
        // database, so rauthy/openfga/the app all crash-loop on a fresh volume. Publish a
        // one-shot seeding container that consumers gate on via WaitForDatabases.
        if (builder.ExecutionContext.IsPublishMode)
        {
            // Pin the published host port so compose exposes postgres deterministically
            // (WithHostPort above only covers run mode).
            server.WithEndpoint("tcp", endpoint =>
            {
                endpoint.Port = Ports.Postgres;
                endpoint.IsExternal = true;
            }, createIfNotExists: false);

            // Exercise the TCP credentials used by the initialization job,
            // so dependents using service_healthy don't start before postgres can serve queries.
            // Image/Build mirror WithLocalComposeBuild in StartServices: the compose deployment
            // builds the pgbackrest-enabled server image from the repo checkout.
            server.PublishAsDockerComposeService((_, svc) =>
            {
                svc.Image = "localhost/froststream-postgres:latest";
                svc.PullPolicy = "build";
                svc.Build = new Aspire.Hosting.Docker.Resources.ServiceNodes.Build
                {
                    Context = "../..",
                    Dockerfile = "AppHost/Full/Infrastructure/PostgresServer/Dockerfile"
                };
                svc.Healthcheck = new()
                {
                    Test = ["CMD-SHELL", "PGPASSWORD=\"$$POSTGRES_PASSWORD\" psql -Xw -h 127.0.0.1 -U \"$$POSTGRES_USER\" -d postgres -c 'SELECT 1' >/dev/null"],
                    Interval = "5s",
                    Timeout = "5s",
                    Retries = 10,
                    StartPeriod = "20s",
                };
            });

            server.WithComposeDependencyCondition(backupInit!.Resource.Name, "service_completed_successfully");

            // WithDbGate (run mode, above) is excluded from the compose publish by the community
            // toolkit, so publish a plain dbgate container with the same connection wiring.
            if (Helpers.DevelopmentToolsEnabled)
            {
                builder
                .AddContainer("dbgate", "docker.io/dbgate/dbgate", "6.1.4")
                .WithHttpEndpoint(port: Ports.DbGate, targetPort: 3000, name: "http")
                .WithExternalHttpEndpoints()
                .WithEnvironment("CONNECTIONS", "con1")
                .WithEnvironment("LABEL_con1", "postgres")
                .WithEnvironment("SERVER_con1", "postgres")
                .WithEnvironment("USER_con1", user)
                .WithEnvironment("PASSWORD_con1", password)
                .WithEnvironment("PORT_con1", "5432")
                .WithEnvironment("ENGINE_con1", "postgres@dbgate-plugin-postgres")
                .WaitFor(server);
            }
        }

        var appDb = server.AddDatabase("froststreamdb");
        var identityDb = server.AddDatabase("rauthydb");
        var fgaDb = server.AddDatabase("openfgadb");
        var dbPassword = builder.AddParameter("rauthy-db-password", identityPassword,
            publishValueAsDefault: false, secret: true);
        var init = skipSetup ? null : builder.AddPostgresInitialization(server, user, password, dbPassword, appDb, identityDb, fgaDb)
            .WithComposeDependencyCondition(server.Resource.Name, "service_healthy");
        return new PostgresResources(user, password, server, appDb, identityDb, fgaDb, backupInit, init, dbPassword);
    }
}
