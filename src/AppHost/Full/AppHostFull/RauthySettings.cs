using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AppHost;

internal static class RauthySettings
{
    internal static readonly string[] Secrets = [
        "RAUTHY_DB_PASSWORD", "RAUTHY_CLIENT_SECRET", "RAUTHY_ADMIN_PASSWORD", "RAUTHY_OPERATOR_PASSWORD",
        "RAUTHY_CLUSTER_API_SECRET", "RAUTHY_CLUSTER_RAFT_SECRET", "ENC_KEYS",
        "RAUTHY_DIRECTORY_API_KEY", "RAUTHY_PROVISION_API_KEY", "RAUTHY_VERIFY_API_KEY"
    ];

    internal static Dictionary<string, string> Read(AppHostHardeningOptions hardening, string storageRoot)
    {
        string Get(string key, string fallback = "") =>
            Environment.GetEnvironmentVariable(key) is { Length: > 0 } value ? value : fallback;
        var authority = Get("RAUTHY_AUTHORITY", $"http://localhost:{Ports.Rauthy}/auth/v1/");
        var origin = Get("FRONTEND_PUBLIC_ORIGIN", $"http://localhost:{Ports.Frontend}").TrimEnd('/');
        if (!Uri.TryCreate(authority, UriKind.Absolute, out var issuer) ||
            authority != issuer.GetLeftPart(UriPartial.Authority) + "/auth/v1/" ||
            !Uri.TryCreate(origin, UriKind.Absolute, out var app) || origin != app.GetLeftPart(UriPartial.Authority) ||
            issuer.UserInfo.Length + app.UserInfo.Length != 0 ||
            (issuer.Scheme != "https" || app.Scheme != "https") &&
            (hardening.IsProduction || issuer.Scheme != "http" || app.Scheme != "http" || !issuer.IsLoopback ||
             !app.IsLoopback || issuer.Port != Ports.Rauthy || hardening.RequireHttpsMetadata))
            throw new InvalidOperationException("Use HTTPS origins and an exact /auth/v1/ issuer, or loopback HTTP with PORT_RAUTHY in development.");

        if (!Get("AUTH_SCOPES", "openid profile email groups").Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .ToHashSet(StringComparer.Ordinal).SetEquals(["openid", "profile", "email", "groups"]))
            throw new InvalidOperationException("AUTH_SCOPES must contain openid profile email groups.");

        var settings = new Dictionary<string, string>
        {
            ["RAUTHY_AUTHORITY"] = authority, ["FRONTEND_PUBLIC_ORIGIN"] = origin,
            ["RAUTHY_CLIENT_ID"] = Get("RAUTHY_CLIENT_ID", "froststream-bff"),
            ["AUTH_API_AUDIENCE"] = Get("AUTH_API_AUDIENCE", "froststream-api"),
            ["RAUTHY_ADMIN_EMAIL"] = Get("RAUTHY_ADMIN_EMAIL"), ["RAUTHY_OPERATOR_EMAIL"] = Get("RAUTHY_OPERATOR_EMAIL"),
            ["RAUTHY_GROUPS"] = Get("RAUTHY_GROUPS"), ["RAUTHY_TRUSTED_PROXIES"] = Get("RAUTHY_TRUSTED_PROXIES"),
            ["ENC_KEY_ACTIVE"] = Get("ENC_KEY_ACTIVE", "froststream")
        };
        if ((issuer.Scheme == "https") != (settings["RAUTHY_TRUSTED_PROXIES"].Length > 0) ||
            !Regex.IsMatch(settings["RAUTHY_CLIENT_ID"], "^[a-zA-Z0-9_-]{2,64}$") ||
            settings["RAUTHY_CLIENT_ID"] == settings["AUTH_API_AUDIENCE"] ||
            !settings["RAUTHY_ADMIN_EMAIL"].Contains('@') || !settings["RAUTHY_OPERATOR_EMAIL"].Contains('@') ||
            settings["RAUTHY_ADMIN_EMAIL"].Equals(settings["RAUTHY_OPERATOR_EMAIL"], StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Check Rauthy proxy networks, client ID, audience and separate administrator and operator emails.");

        if (issuer.Scheme == "https")
        {
            foreach (var cidr in settings["RAUTHY_TRUSTED_PROXIES"].Split(',', StringSplitOptions.TrimEntries))
                if (!System.Net.IPNetwork.TryParse(cidr, out var network) || network.PrefixLength == 0)
                    throw new InvalidOperationException("RAUTHY_TRUSTED_PROXIES requires explicit trusted CIDRs.");
        }

        var defaults = !hardening.IsProduction && Secrets.Any(name => Get(name).Length == 0)
            ? DevelopmentSecrets(storageRoot, settings["ENC_KEY_ACTIVE"]) : new Dictionary<string, string>();
        foreach (var key in Secrets)
        {
            var value = Get(key, defaults.GetValueOrDefault(key, ""));
            if (value.Length < 32)
                throw new InvalidOperationException($"Missing or weak {key}.");
            settings[key] = value;
        }
        if (Secrets.Select(k => settings[k]).Distinct(StringComparer.Ordinal).Count() != Secrets.Length)
            throw new InvalidOperationException("Rauthy credentials must be distinct.");
        return settings;
    }

    // Direct Aspire runs have no installer. Keep development credentials outside the source and media trees.
    private static Dictionary<string, string> DevelopmentSecrets(string storageRoot, string keyId)
    {
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(storageRoot)))[..16];
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FrostStream");
        var file = Path.Combine(folder, $"rauthy-{id}.json");
        if (File.Exists(file)) return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
        Directory.CreateDirectory(folder);
        var data = Secrets.ToDictionary(name => name, name => name switch
        {
            "ENC_KEYS" => keyId + "/" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            _ => (name.EndsWith("_API_KEY", StringComparison.Ordinal) ? name.Split('_')[1].ToLowerInvariant() + "$" : "")
                + Convert.ToHexString(RandomNumberGenerator.GetBytes(32))
        });
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var output = new FileStream(file, options);
        JsonSerializer.Serialize(output, data);
        return data;
    }
}
