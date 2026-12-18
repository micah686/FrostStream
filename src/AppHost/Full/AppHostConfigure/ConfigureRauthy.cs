using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace AppHost;

public sealed class ConfigureRauthy(
    IDistributedApplicationBuilder builder,
    IResourceBuilder<ParameterResource> authority,
    IResourceBuilder<ParameterResource> origin,
    IResourceBuilder<ParameterResource> operatorEmail,
    IReadOnlyDictionary<string, string> settings,
    IReadOnlyDictionary<string, IResourceBuilder<ParameterResource>> credentials)
{
    public const string ConfigVolume = "froststream-rauthy-config";

    private IResourceBuilder<ContainerResource> Setup(string step) =>
        builder.AddContainer("rauthy-" + step, "mcr.microsoft.com/dotnet/sdk", "10.0")
            .WithSetupScript("rauthy/setup.cs", "/setup.cs")
            .WithPortableBindMount(Path.Combine(builder.AppHostDirectory, "configs", "rauthy", "default.toml"),
                "../../AppHost/Full/AppHostFull/configs/rauthy/default.toml", "/default.toml", isReadOnly: true)
            .WithArgs("dotnet", "run", "/setup.cs", "--", step)
            .WithVolume(ConfigVolume, "/identity")
            .WithEnvironment("RAUTHY_AUTHORITY", authority)
            .WithEnvironment("FRONTEND_PUBLIC_ORIGIN", origin)
            .WithEnvironment("RAUTHY_CLIENT_ID", settings["RAUTHY_CLIENT_ID"])
            .WithEnvironment("RAUTHY_OPERATOR_EMAIL", operatorEmail)
            .WithEnvironment("RAUTHY_GROUPS", settings["RAUTHY_GROUPS"]);

    public IResourceBuilder<ContainerResource> AddRauthyConfiguration(
        PostgresResources postgres, IResourceBuilder<ParameterResource> adminEmail)
    {
        var configure = Setup("configure")
            .WithEnvironment("RAUTHY_DB_PASSWORD", postgres.RauthyPassword)
            .WithEnvironment("RAUTHY_ADMIN_EMAIL", adminEmail)
            .WithEnvironment("RAUTHY_TRUSTED_PROXIES", settings["RAUTHY_TRUSTED_PROXIES"])
            .WithEnvironment("ENC_KEY_ACTIVE", settings["ENC_KEY_ACTIVE"])
            .WaitForDatabases(postgres);
        foreach (var (name, resource) in credentials)
            configure.WithEnvironment(name, resource);
        return configure;
    }

    public IResourceBuilder<ContainerResource> AddRauthyVerification(IResourceBuilder<ContainerResource> server)
    {
        // The distroless server has no shell or curl. The verifier polls health before API calls.
        var verify = Setup("verify")
            .WithEnvironment("AUTH_API_AUDIENCE", settings["AUTH_API_AUDIENCE"])
            .WaitFor(server);
        foreach (var name in new[] { "RAUTHY_DIRECTORY_API_KEY", "RAUTHY_PROVISION_API_KEY", "RAUTHY_VERIFY_API_KEY" })
            verify.WithEnvironment(name, credentials[name]);
        return verify;
    }
}
