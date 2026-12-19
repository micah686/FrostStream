namespace AppHost;

public sealed record RauthyResources(
    IResourceBuilder<ParameterResource> Authority,
    IResourceBuilder<ParameterResource> Origin,
    string ClientId,
    string Audience,
    IResourceBuilder<ParameterResource> ClientSecret,
    IResourceBuilder<ParameterResource> DirectoryKey,
    IResourceBuilder<ContainerResource>? Verifier,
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

        var setup = new ConfigureRauthy(builder, authority, origin, operatorEmail, settings, credentials);
        var skipSetup = builder.ExecutionContext.IsRunMode && File.Exists(Path.Combine(AppContext.BaseDirectory, ".first_run"));
        var configure = skipSetup ? null : setup.AddRauthyConfiguration(postgres, adminEmail)
            .WithComposeDependencyCondition(postgres.Init!.Resource.Name, "service_completed_successfully");

        var server = builder.AddContainer("rauthy", "ghcr.io/sebadob/rauthy", "0.38.3")
            .WithImageSHA256("f49977b946078400e6e112cfea020d4d242b8fa6f99661dd7e9eef63cf36f69d")
            .WithVolume(ConfigureRauthy.ConfigVolume, "/identity", isReadOnly: true)
            .WithArgs("serve", "-c", "/identity/config.toml")
            .WithHttpEndpoint(port: Ports.Rauthy, targetPort: 8080, name: "http")
            .WithExternalHttpEndpoints()
            .PublishAsDockerComposeService((_, service) =>
            {
                service.Restart = "unless-stopped";
                if (loopback)
                    for (var i = 0; i < service.Ports.Count; i++)
                        service.Ports[i] = "127.0.0.1:" + service.Ports[i];
            });

        if (configure is not null) server.WaitForCompletion(configure)
            .WithComposeDependencyCondition(configure.Resource.Name, "service_completed_successfully");
        var verify = skipSetup ? null : setup.AddRauthyVerification(server);
        return new(authority, origin, clientId, settings["AUTH_API_AUDIENCE"], credentials["RAUTHY_CLIENT_SECRET"],
            credentials["RAUTHY_DIRECTORY_API_KEY"], verify, loopback);
    }
}
