using System.Security.Cryptography;
using System.Diagnostics;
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

        foreach (var name in new[] { "RAUTHY_ADMIN_PASSWORD", "RAUTHY_OPERATOR_PASSWORD" })
            if (Get(name).Length == 0)
                throw new InvalidOperationException($"Set {name} in aspire-development.env.");

        var defaults = !hardening.IsProduction && Secrets.Any(name => Get(name).Length == 0)
            ? DevelopmentSecrets(storageRoot, settings["ENC_KEY_ACTIVE"]) : new Dictionary<string, string>();
        foreach (var key in Secrets)
        {
            var value = Get(key, defaults.GetValueOrDefault(key, ""));
            if (value.Length < (key is "RAUTHY_ADMIN_PASSWORD" or "RAUTHY_OPERATOR_PASSWORD" ? 1 : 32))
                throw new InvalidOperationException($"Missing or weak {key}.");
            settings[key] = value;
        }
        if (Secrets.Select(k => settings[k]).Distinct(StringComparer.Ordinal).Count() != Secrets.Length)
            throw new InvalidOperationException("Rauthy credentials must be distinct.");
        return settings;
    }

    // Keep generated development credentials in a Docker volume.
    private static Dictionary<string, string> DevelopmentSecrets(string storageRoot, string keyId)
    {
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(storageRoot)))[..16];
        var volume = $"froststream-rauthy-secrets-{id.ToLowerInvariant()}";
        const string script = """
            import base64, json, os, secrets, sys
            path = '/state/secrets.json'
            if os.path.exists(path):
                with open(path) as f: data = json.load(f)
            else:
                names = json.loads(sys.argv[1])
                keyid = sys.argv[2]
                data = {name: (keyid + '/' + base64.b64encode(secrets.token_bytes(32)).decode()
                        if name == 'ENC_KEYS' else
                        ((name.split('_')[1].lower() + '$') if name.endswith('_API_KEY') else '') + secrets.token_hex(32))
                        for name in names}
            if not os.path.exists(path):
                fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
                with os.fdopen(fd, 'w') as f: json.dump(data, f)
            print(json.dumps(data))
            """;
        var start = new ProcessStartInfo("docker")
        {
            RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var arg in new[] { "run", "--rm", "--mount", $"type=volume,source={volume},target=/state",
                     $"{ContainerImages.Python}:{ContainerImages.PythonTag}@sha256:{ContainerImages.PythonDigest}", "python", "-c", script, JsonSerializer.Serialize(Secrets), keyId })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Docker.");
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Cannot access the Rauthy credentials volume. Check Docker: {error}");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(output)
               ?? throw new InvalidOperationException("The Rauthy credentials volume is invalid.");
    }
}
