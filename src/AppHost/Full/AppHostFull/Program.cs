using AppHost;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using DotNetEnv;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Security.Cryptography;

var builder = DistributedApplication.CreateBuilder(args);


var compose = builder.AddDockerComposeEnvironment("aspire-docker-demo")
    // WithLocalComposeBuild pins literal image names in the yaml, so the publisher's
    // <SERVICE>_IMAGE placeholders are never referenced — keep them out of .env.
    .ConfigureEnvFile(env =>
    {
        foreach (var key in env.Keys.Where(static k => k.EndsWith("_IMAGE", StringComparison.Ordinal)).ToList())
        {
            env.Remove(key);
        }
        // Aspire publish deliberately strips parameter values from .env. The profile
        // generator requests a private companion file and installs it after publication.
        if (Environment.GetEnvironmentVariable("FROSTSTREAM_PROFILE_ENV_OUTPUT") is { Length: > 0 } output)
        {
            var lines = new List<string>();
            foreach (var (name, variable) in env)
            {
                var value = variable.Source is ParameterResource parameter
                    ? parameter.GetValueAsync(CancellationToken.None).GetAwaiter().GetResult()
                    : variable.DefaultValue;
                // Compose single quotes preserve literal dollars and spaces in secrets.
                lines.Add(name + "='" + (value ?? "").Replace("'", "\\'") + "'");
            }
            File.WriteAllLines(output, lines);
        }
    });


// aspire-development.env is the source of truth for all configurable environment
// variables (mode flags, image tags, secrets, tunables). Values in the file override
// variables inherited from the shell.
var devEnvFile = Path.GetFullPath(
    Environment.GetEnvironmentVariable("FROSTSTREAM_ENV_FILE") ??
    Path.Combine(builder.AppHostDirectory, "..", "..", "..", "Shared", "Hosting", "AppHostCommon", "aspire-development.env"));
if (File.Exists(devEnvFile))
{
    Env.Load(devEnvFile);
}

// Empty optional path values mean "use the deployment default". Remove them before Aspire
// snapshots environment variables into configuration, otherwise parameter publication emits
// an empty bind source instead of the Compose-safe default.
if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FROSTSTREAM_BACKUP_ROOT")))
{
    Environment.SetEnvironmentVariable("FROSTSTREAM_BACKUP_ROOT", null);
}

builder.Configuration.AddEnvironmentVariables();
compose.WithDashboard(Helpers.DevelopmentToolsEnabled);

Helpers.RejectObsoleteFullIdentityConfiguration();
var hardening = AppHostHardening.Read();
AppHostHardening.Validate(hardening);
var sharedStorageRoot = ResolveStorageRoot(builder);
var identity = RauthySettings.Read(hardening, sharedStorageRoot);
var typesenseApiKey = builder.AddParameter("typesense-api-key", hardening.TypesenseApiKey,
    publishValueAsDefault: false, secret: true);
var typesense = StartTypesense.Start(builder, typesenseApiKey);
var potProvider = StartPotProvider.Start(builder);
var clickHouse = StartClickHouse.Start(builder);

var openBaoToken = builder.AddParameter("openbao-token", hardening.OpenBaoToken,
    publishValueAsDefault: false, secret: true);
var mediaProcessorStorageToken = builder.AddParameter(
    "media-processor-storage-token",
    string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEDIA_PROCESSOR_STORAGE_TOKEN"))
        ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        : Environment.GetEnvironmentVariable("MEDIA_PROCESSOR_STORAGE_TOKEN")!,
    publishValueAsDefault: false,
    secret: true);
var nats = StartNats.Start(builder);
var postgres = StartPostgres.Start(builder, sharedStorageRoot, identity["RAUTHY_DB_PASSWORD"]);
var openBaoResources = StartOpenBao.Start(builder, sharedStorageRoot, openBaoToken);
var rauthy = StartRauthy.Start(builder, postgres, identity);
var openFga = StartOpenFga.Start(builder, postgres, hardening);
var backupApiToken = builder.AddParameter(
    "backup-api-token",
    string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BACKUP_API_TOKEN"))
        ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        : Environment.GetEnvironmentVariable("BACKUP_API_TOKEN")!,
    publishValueAsDefault: false,
    secret: true);
var backupService = StartBackupService.Start(builder, sharedStorageRoot, nats, postgres, openBaoResources, openBaoToken, backupApiToken);
StartServices.Wire(builder, hardening, sharedStorageRoot, nats, postgres, openBaoResources,
    openBaoToken, mediaProcessorStorageToken, typesense, typesenseApiKey, rauthy, openFga, potProvider, backupService, backupApiToken, clickHouse);
var app = builder.Build();
if (builder.ExecutionContext.IsRunMode)
{
    var marker = Path.Combine(AppContext.BaseDirectory, ".first_run");
    if (!File.Exists(marker))
    {
        var notifications = app.Services.GetRequiredService<ResourceNotificationService>();
        var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
        _ = Task.Run(async () =>
        {
            try
            {
                // These resources are gated by the setup jobs; waiting for all of them
                // prevents an interrupted or failed startup from creating the marker.
                foreach (var name in new[] { "postgres", "openbao", "openfga", "rauthy", "nats", "typesense", "databridge", "webapi", "worker", "mediaprocessor", "scheduler", "backupservice", "frontend" })
                    await notifications.WaitForResourceHealthyAsync(name, lifetime.ApplicationStopping);
                await File.WriteAllTextAsync(marker, "", lifetime.ApplicationStopping);
            }
            catch (OperationCanceledException) when (lifetime.ApplicationStopping.IsCancellationRequested) { }
        });
    }
}
app.Run();

static string ResolveStorageRoot(IDistributedApplicationBuilder builder)
{
    var configured = Environment.GetEnvironmentVariable("FROSTSTREAM_STORAGE_ROOT");
    var root = string.IsNullOrWhiteSpace(configured)
        ? Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "..", "full-data"))
        : configured;

    if (!Path.IsPathRooted(root))
    {
        throw new InvalidOperationException(
            $"FROSTSTREAM_STORAGE_ROOT must be an absolute path, but was '{root}'.");
    }

    root = Path.GetFullPath(root);
    Directory.CreateDirectory(root);
    return root;
}
