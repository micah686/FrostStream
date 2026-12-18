#!/usr/bin/env dotnet
#:package Tomlyn@2.11.2
#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true
using System.Net;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Tomlyn;
using Tomlyn.Model;

const string root = "/identity";
const string bootstrap = root + "/bootstrap";
string Env(string name) => Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException("Missing " + name);
string Optional(string name) => Environment.GetEnvironmentVariable(name) ?? "";
void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
string Json(object? value) => JsonSerializer.Serialize(value);
var issuer = Env("RAUTHY_AUTHORITY");
var publicUri = new Uri(issuer);
var origin = Env("FRONTEND_PUBLIC_ORIGIN");
var clientId = Env("RAUTHY_CLIENT_ID");
var groups = new HashSet<string>(["admins", "users", "viewers", "owner"], StringComparer.Ordinal);
groups.UnionWith(Optional("RAUTHY_GROUPS").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
Dictionary<string, object?> Client() => new() {
    ["name"] = "FrostStream", ["client_uri"] = origin, ["enabled"] = true,
    ["redirect_uris"] = new[] { origin + "/auth/callback" }, ["post_logout_redirect_uris"] = new[] { origin + "/" },
    ["flows_enabled"] = new[] { "authorization_code", "refresh_token" }, ["challenges"] = new[] { "S256" },
    ["access_token_alg"] = "RS256", ["id_token_alg"] = "RS256", ["force_mfa"] = false,
    ["auth_code_lifetime"] = 60, ["access_token_lifetime"] = 300,
    ["scopes"] = new[] { "openid", "profile", "email", "groups" }, ["default_scopes"] = new[] { "openid" }
};
object Key(string variable, Dictionary<string, string[]> rights, long? exp = null) {
    var parts = Env(variable).Split('$', 2);
    Require(parts.Length == 2 && Regex.IsMatch(parts[0], "^[a-zA-Z0-9_-]{2,24}$") && Regex.IsMatch(parts[1], "^[a-zA-Z0-9]{32,128}$"), "Invalid API key format");
    return new { name = parts[0], secret = new { Plain = parts[1] }, exp, access = rights.Select(x => new { group = x.Key, access_rights = x.Value }) };
}
void Write(string path, string contents) {
    var tmp = path + ".tmp";
    File.WriteAllText(tmp, contents);
    File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    Require(Native.chown(tmp, 10001, 10001) == 0, "Cannot set file owner");
    File.Move(tmp, path, true);
}
void Configure() {
    Native.umask(0x3f);
    Directory.CreateDirectory(bootstrap);
    File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    File.SetUnixFileMode(bootstrap, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    Require(Native.chown(root, 10001, 10001) == 0 && Native.chown(bootstrap, 10001, 10001) == 0, "Cannot set directory owner");
    const string message = "Missing or invalid ENC_KEYS. Restore the original private installation settings and ENC_KEY_ACTIVE from escrow.";
    var enc = Optional("ENC_KEYS").Split('/', 2);
    byte[] bytes;
    try { bytes = enc.Length == 2 ? Convert.FromBase64String(enc[1]) : []; } catch (FormatException) { bytes = []; }
    Require(enc.Length == 2 && enc[0] == Optional("ENC_KEY_ACTIVE") && Regex.IsMatch(enc[0], "^[a-zA-Z0-9_-]{2,32}$") && bytes.Length == 32, message);
    var proxies = Optional("RAUTHY_TRUSTED_PROXIES").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var secure = publicUri.Scheme == "https";
    Require(secure == (proxies.Length > 0) && proxies.All(p => System.Net.IPNetwork.TryParse(p, out var network) && network.PrefixLength > 0), "Invalid proxy network configuration");
    Require(groups.All(g => Regex.IsMatch(g, "^[a-zA-Z0-9_/-]{2,64}$")), "Invalid group");
    var first = !File.Exists(root + "/verified");
    var config = TomlSerializer.Deserialize<TomlTable>(File.ReadAllText("/default.toml"))
        ?? throw new InvalidOperationException("Invalid Rauthy configuration");
    TomlTable Section(string name) => config[name] as TomlTable
        ?? throw new InvalidOperationException("Missing configuration section: " + name);
    if (first) {
        Require(!string.Equals(Env("RAUTHY_ADMIN_EMAIL"), Env("RAUTHY_OPERATOR_EMAIL"), StringComparison.OrdinalIgnoreCase), "Separate administration and operator accounts required");
        Section("bootstrap")["admin_email"] = Env("RAUTHY_ADMIN_EMAIL");
        Section("bootstrap")["password_plain"] = Env("RAUTHY_ADMIN_PASSWORD");
        Write(bootstrap + "/users.json", Json(new[] { new { email = Env("RAUTHY_OPERATOR_EMAIL"), given_name = "Operator", roles = new[] { "user" }, groups = new[] { "admins" }, enabled = true, email_verified = true, password = new { Plain = Env("RAUTHY_OPERATOR_PASSWORD") } } }));
        string[] names = ["RAUTHY_DIRECTORY_API_KEY", "RAUTHY_VERIFY_API_KEY", "RAUTHY_PROVISION_API_KEY"];
        Require(names.Select(n => Env(n).Split('$')[0]).Distinct().Count() == 3, "Overlapping API keys");
        Write(bootstrap + "/api_keys.json", Json(new[] { Key(names[0], new() { ["Users"] = ["read"], ["Groups"] = ["read"] }), Key(names[1], new() { ["Clients"] = ["read"] }), Key(names[2], new() { ["Clients"] = ["update"] }, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 900) }));
    }
    Write(bootstrap + "/groups.json", Json(groups.Except(["admin", "user"]).Order().Select(g => new { name = g })));
    var client = Client(); client["id"] = clientId; client["secret"] = new { Plain = Env("RAUTHY_CLIENT_SECRET") };
    Write(bootstrap + "/clients.json", Json(new[] { client }));
    Section("access")["cookie_mode"] = secure ? "host" : "danger-insecure";
    Section("cluster")["secret_api"] = Env("RAUTHY_CLUSTER_API_SECRET");
    Section("cluster")["secret_raft"] = Env("RAUTHY_CLUSTER_RAFT_SECRET");
    Section("database")["pg_password"] = Env("RAUTHY_DB_PASSWORD");
    Section("encryption")["keys"] = new TomlArray { Env("ENC_KEYS") };
    Section("encryption")["key_active"] = enc[0];
    Section("server")["pub_url"] = publicUri.Authority;
    Section("server")["proxy_mode"] = secure;
    var trustedProxies = new TomlArray();
    foreach (var proxy in proxies) trustedProxies.Add(proxy);
    Section("server")["trusted_proxies"] = trustedProxies;
    Section("webauthn")["rp_id"] = publicUri.Host;
    Section("webauthn")["rp_origin"] = publicUri.Scheme + "://" + publicUri.Authority + (publicUri.IsDefaultPort && !issuer.Split('/')[2].Contains(':') ? ":443" : "");
    Write(root + "/config.toml", TomlSerializer.Serialize(config));
}
using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(5) };
async Task<JsonNode> Request(string path, string? credential = null, JsonNode? body = null) {
    var baseUrl = publicUri.Scheme == "https" ? issuer : "http://rauthy:8080/auth/v1/";
    using var req = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Put, baseUrl + path);
    if (credential != null) req.Headers.TryAddWithoutValidation("Authorization", "API-Key " + Env(credential));
    if (body != null) req.Content = JsonContent.Create(body);
    using var response = await http.SendAsync(req); response.EnsureSuccessStatusCode();
    return JsonNode.Parse(await response.Content.ReadAsStringAsync()) ?? new JsonObject();
}
async Task Verify() {
    for (var i = 0; ; i++) {
        try { await Request("health"); break; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { if (i == 89) throw new InvalidOperationException("Rauthy health check timed out"); await Task.Delay(2000); }
    }
    var discovery = await Request(".well-known/openid-configuration");
    Require((string?)discovery["issuer"] == issuer && (string?)discovery["jwks_uri"] == issuer + "oidc/certs" && (string?)discovery["token_endpoint"] == issuer + "oidc/token" && (string?)discovery["authorization_endpoint"] == issuer + "oidc/authorize", "Unexpected discovery document");
    var keys = (await Request("oidc/certs"))["keys"]!.AsArray();
    Require(keys.Any(k => (string?)k?["alg"] == "RS256" && (string?)k?["kty"] == "RSA" && !string.IsNullOrEmpty((string?)k?["kid"]) && !string.IsNullOrEmpty((string?)k?["e"]) && ((string?)k?["n"])?.Length >= 342), "Missing RS256 signing key");
    const string directory = "RAUTHY_DIRECTORY_API_KEY";
    var remoteGroups = (await Request("groups", directory)).AsArray().Select(g => (string)g!["name"]!).ToHashSet();
    Require(groups.IsSubsetOf(remoteGroups), "Missing managed groups");
    var path = "clients/" + clientId;
    var current = await Request(path, "RAUTHY_VERIFY_API_KEY");
    var audience = new[] { Env("AUTH_API_AUDIENCE") };
    bool Equal(JsonNode? a, JsonNode? b) => a is JsonArray aa && b is JsonArray bb ? aa.Select(x => x?.ToJsonString()).Order().SequenceEqual(bb.Select(x => x?.ToJsonString()).Order()) : JsonNode.DeepEquals(a, b);
    if (!Equal(current["default_aud"], JsonSerializer.SerializeToNode(audience))) {
        current["default_aud"] = JsonSerializer.SerializeToNode(audience);
        await Request(path, "RAUTHY_PROVISION_API_KEY", current);
        current = await Request(path, "RAUTHY_VERIFY_API_KEY");
    }
    var expected = Client(); expected["confidential"] = true; expected["default_aud"] = audience;
    foreach (var (field, value) in expected) Require(Equal(current[field], JsonSerializer.SerializeToNode(value)), "Unexpected client setting " + field);
    if (!File.Exists(root + "/verified")) {
        var op = await Request("users/email/" + Uri.EscapeDataString(Env("RAUTHY_OPERATOR_EMAIL")), directory);
        Require((bool?)op["enabled"] == true && op["groups"]!.AsArray().Any(g => (string?)g == "admins") && Equal(op["roles"], JsonSerializer.SerializeToNode(new[] { "user" })), "Initial operator verification failed");
        File.Delete(bootstrap + "/users.json"); File.Delete(bootstrap + "/api_keys.json");
        var config = TomlSerializer.Deserialize<TomlTable>(File.ReadAllText(root + "/config.toml"))
            ?? throw new InvalidOperationException("Invalid Rauthy configuration");
        ((TomlTable)config["bootstrap"]!).Remove("password_plain");
        Write(root + "/config.toml", TomlSerializer.Serialize(config));
        Write(root + "/verified", "ok");
    }
    Console.WriteLine("Rauthy discovery, signing keys, groups and client verified");
}
try { if (args.Length != 1) throw new InvalidOperationException("Expected configure or verify"); if (args[0] == "configure") Configure(); else if (args[0] == "verify") await Verify(); else throw new InvalidOperationException("Unknown setup step"); }
catch (InvalidOperationException e) { Console.Error.WriteLine(e.Message); Environment.ExitCode = 1; }
catch (HttpRequestException e) { Console.Error.WriteLine("Rauthy API returned HTTP " + (int?)e.StatusCode); Environment.ExitCode = 1; }
catch (Exception e) { Console.Error.WriteLine("Rauthy setup failed (" + e.GetType().Name + ")"); Environment.ExitCode = 1; }
static class Native {
    [DllImport("libc", SetLastError = true)] public static extern int chown(string path, uint owner, uint group);
    [DllImport("libc")] public static extern uint umask(uint mask);
}
