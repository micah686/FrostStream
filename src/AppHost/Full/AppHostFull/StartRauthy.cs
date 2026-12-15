namespace AppHost;

public sealed record RauthyResources(
    IResourceBuilder<ParameterResource> Authority,
    IResourceBuilder<ParameterResource> Origin,
    string ClientId,
    string Audience,
    IResourceBuilder<ParameterResource> ClientSecret,
    IResourceBuilder<ParameterResource> DirectoryKey,
    IResourceBuilder<ContainerResource> Verifier,
    bool Loopback);

public static class StartRauthy
{
    public static RauthyResources Start(IDistributedApplicationBuilder builder, PostgresResources postgres,
        Dictionary<string, string> settings)
    {
        var authority = builder.AddParameter("rauthy-authority", settings["RAUTHY_AUTHORITY"], publishValueAsDefault: false);
        var origin = builder.AddParameter("frontend-public-origin", settings["FRONTEND_PUBLIC_ORIGIN"], publishValueAsDefault: false);
        var clientId = settings["RAUTHY_CLIENT_ID"];
        var adminEmail = builder.AddParameter("rauthy-admin-email", settings["RAUTHY_ADMIN_EMAIL"], publishValueAsDefault: false);
        var operatorEmail = builder.AddParameter("rauthy-operator-email", settings["RAUTHY_OPERATOR_EMAIL"], publishValueAsDefault: false);
        var loopback = new Uri(settings["RAUTHY_AUTHORITY"]).Scheme == "http";
        var credentials = RauthySettings.Secrets.Where(key => key != "RAUTHY_DB_PASSWORD")
            .ToDictionary(key => key, key => builder.AddParameter(key.ToLowerInvariant().Replace('_', '-'),
                settings[key], publishValueAsDefault: false, secret: true));

        IResourceBuilder<ContainerResource> Setup(string step) =>
            builder.AddContainer("rauthy-" + step, "docker.io/library/python", "3.13-alpine")
                .WithImageSHA256("b47659d21a60135f52f162f9a9234784dcef99bdbaf6cd57c8486bfd0eddb29d")
                .WithPortableBindMount(Path.Combine(builder.AppHostDirectory, "configs/rauthy/setup.py"),
                    "../../AppHost/Full/AppHostFull/configs/rauthy/setup.py", "/setup.py", true)
                .WithArgs("python", "/setup.py", step)
                .WithVolume("froststream-rauthy-config", "/identity")
                .WithEnvironment("RAUTHY_AUTHORITY", authority)
                .WithEnvironment("FRONTEND_PUBLIC_ORIGIN", origin)
                .WithEnvironment("RAUTHY_CLIENT_ID", clientId)
                .WithEnvironment("RAUTHY_OPERATOR_EMAIL", operatorEmail)
                .WithEnvironment("RAUTHY_GROUPS", settings["RAUTHY_GROUPS"]);

        var configure = Setup("configure")
            .WithEnvironment("RAUTHY_DB_PASSWORD", postgres.RauthyPassword)
            .WithEnvironment("RAUTHY_ADMIN_EMAIL", adminEmail)
            .WithEnvironment("RAUTHY_TRUSTED_PROXIES", settings["RAUTHY_TRUSTED_PROXIES"])
            .WithEnvironment("ENC_KEY_ACTIVE", settings["ENC_KEY_ACTIVE"])
            .WaitForDatabases(postgres)
            .WithComposeDependencyCondition("postgres-init", "service_completed_successfully");
        foreach (var (name, resource) in credentials)
            configure.WithEnvironment(name, resource);

        var server = builder.AddContainer("rauthy", "ghcr.io/sebadob/rauthy", "0.38.3")
            .WithImageSHA256("f49977b946078400e6e112cfea020d4d242b8fa6f99661dd7e9eef63cf36f69d")
            .WithVolume("froststream-rauthy-config", "/identity", isReadOnly: true)
            .WithArgs("serve", "-c", "/identity/config.toml")
            .WithHttpEndpoint(port: Ports.Rauthy, targetPort: 8080, name: "http")
            .WithExternalHttpEndpoints()
            .WaitForCompletion(configure)
            .WithComposeDependencyCondition("rauthy-configure", "service_completed_successfully")
            .PublishAsDockerComposeService((_, service) =>
            {
                service.Restart = "unless-stopped";
                if (loopback)
                    for (var i = 0; i < service.Ports.Count; i++)
                        service.Ports[i] = "127.0.0.1:" + service.Ports[i];
            });

        // The distroless server has no shell or curl. The verifier polls health before API calls.
        var verify = Setup("verify")
            .WithEnvironment("AUTH_API_AUDIENCE", settings["AUTH_API_AUDIENCE"])
            .WaitFor(server);
        foreach (var name in new[] { "RAUTHY_DIRECTORY_API_KEY", "RAUTHY_PROVISION_API_KEY", "RAUTHY_VERIFY_API_KEY" })
            verify.WithEnvironment(name, credentials[name]);
        return new(authority, origin, clientId, settings["AUTH_API_AUDIENCE"], credentials["RAUTHY_CLIENT_SECRET"],
            credentials["RAUTHY_DIRECTORY_API_KEY"], verify, loopback);
    }
}
