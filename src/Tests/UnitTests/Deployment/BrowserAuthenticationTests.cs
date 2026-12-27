using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Shared.Auth;
using Shared.Deployment;
using Shouldly;
using UnitTests.WebAPI.Auth;
using WebAPI;
using WebAPI.Auth;
using WebAPI.Features.Auth.Controllers;
using YtDlpSharpLib.Provisioning;

namespace UnitTests.Deployment;

public sealed partial class LiteHostStartupTests
{
    private const string SettingsPath = "/api/auth/settings";
    private const string SignInPath = "/api/auth/signin";
    private const string MePath = "/api/auth/me";
    private const string Password = "household-password";
    private static readonly ProfileEdit Owner = new(AuthConstants.SingleUserSubject, "Admin");

    private static async Task WithBrowser(Func<HttpClient, Task> test, HttpMessageHandler? provider = null)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var builder = Builder(dir.FullName);
            ReplaceDownloader(builder, Task.FromResult(new BinaryDownloadResult()));
            if (provider != null)
                builder.Services.AddHttpClient(ProfileOidc.Scheme).ConfigurePrimaryHttpMessageHandler(() => provider);
            await using var app = builder.Build();
            app.Urls.Add("http://127.0.0.1:0");
            app.MapWebAPIModule();
            await app.InitializeApplicationAsync();
            await app.StartAsync();
            try
            {
                using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.Single()) };
                client.DefaultRequestHeaders.Add("X-FrostStream-Login", "1");
                await test(client);
            }
            finally { await app.StopAsync(); }
        }
        finally { dir.Delete(true); }
    }

    private static async Task<Guid> Admin(HttpClient client)
    {
        var token = await client.GetFromJsonAsync<AuthCsrfResponse>("/api/auth/csrf");
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", token!.Token);
        var settings = await client.GetStringAsync(SettingsPath);
        settings.ShouldNotContain(Password);
        settings.ShouldNotContain("passwordHash");
        return JsonDocument.Parse(settings).RootElement.GetProperty("revision").GetGuid();
    }

    [Test]
    public Task Shared_Requires_Login_Before_Picking_And_Per_Profile_Requires_Fresh_Credentials() =>
        WithBrowser(async client =>
        {
            var request = new AuthenticationEdit(Guid.Empty, LoginMode.Shared, true, [Owner, new(null, "Sam")], Password: Password);
            (await client.PutAsJsonAsync(SettingsPath, request)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            request = request with { Revision = await Admin(client) };
            (await client.PutAsJsonAsync(SettingsPath, request with { Password = null })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await client.PutAsJsonAsync(SettingsPath, request with { Activate = false, Profiles = [Owner] })).EnsureSuccessStatusCode();
            (await client.GetFromJsonAsync<AuthMeResponse>(MePath))!.LoginMode.ShouldBe(LoginMode.None);
            (await client.PutAsJsonAsync(SettingsPath, request)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
            request = request with { Revision = await Admin(client), Password = null };
            (await client.PutAsJsonAsync(SettingsPath, request)).EnsureSuccessStatusCode();
            (await client.GetAsync(MePath)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await client.PostAsJsonAsync("/api/archive", new { action = "list" })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await client.GetStringAsync(SignInPath)).ShouldNotContain("Sam");
            (await client.PostAsJsonAsync(SignInPath, new SignInInput("Admin"))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await client.PostAsJsonAsync(SignInPath, new SignInInput(Password: Password))).EnsureSuccessStatusCode();
            (await client.GetAsync(MePath)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await client.PostAsJsonAsync(SignInPath, new SignInInput("Sam"))).EnsureSuccessStatusCode();
            var sam = (await client.GetFromJsonAsync<AuthMeResponse>(MePath))!.Profile.Subject;
            sam.ShouldNotBe(AuthConstants.SingleUserSubject);
            (await client.GetAsync(SettingsPath)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await client.PostAsJsonAsync(SignInPath, new SignInInput("Admin"))).EnsureSuccessStatusCode();
            var perProfile = new AuthenticationEdit(await Admin(client), LoginMode.Profile, true,
                [Owner with { Password = Password }, new(sam, "Sam", "sams-password")]);
            (await client.PutAsJsonAsync(SettingsPath, perProfile)).EnsureSuccessStatusCode();
            (await client.GetAsync(MePath)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await client.PostAsJsonAsync(SignInPath, new SignInInput("Sam", Password))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await client.PostAsJsonAsync(SignInPath, new SignInInput("Sam", "sams-password"))).EnsureSuccessStatusCode();
            (await client.PostAsJsonAsync(SignInPath, new SignInInput("Admin"))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await client.GetFromJsonAsync<AuthMeResponse>(MePath))!.Profile.Subject.ShouldBe(sam);
            (await client.PostAsJsonAsync(SignInPath, new SignInInput("Admin", Password))).EnsureSuccessStatusCode();
            await Admin(client);
            (await client.PostAsync("/auth/logout", null)).EnsureSuccessStatusCode();
            (await client.GetAsync(MePath)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        });

    [Test]
    public Task None_Picks_Profiles_And_Proxy_Rejects_Unverified_Requests() =>
        WithBrowser(async client =>
        {
            var none = new AuthenticationEdit(await Admin(client), LoginMode.None, true, [Owner, new(null, "Viewer")]);
            (await client.PutAsJsonAsync(SettingsPath, none)).EnsureSuccessStatusCode();
            (await client.GetAsync(MePath)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await client.PostAsJsonAsync(SignInPath, new SignInInput("Admin"))).EnsureSuccessStatusCode();
            var key = new string('a', 48);
            var proxy = new AuthenticationEdit(await Admin(client), LoginMode.Proxy, true,
                [Owner with { ProxyIdentity = "alice" }], Proxy: new(Address: "127.0.0.1"), ProxyKey: key);
            client.DefaultRequestHeaders.Add("Remote-User", "alice");
            (await client.PutAsJsonAsync(SettingsPath, proxy)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            client.DefaultRequestHeaders.Add(ProxyConfiguration.KeyHeader, key);
            (await client.PutAsJsonAsync(SettingsPath, proxy with { Proxy = new(Address: "192.0.2.1") })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await client.PutAsJsonAsync(SettingsPath, proxy)).EnsureSuccessStatusCode();
            (await client.GetStringAsync(SettingsPath)).ShouldNotContain(key);
            client.DefaultRequestHeaders.Add("Remote-User", "mallory");
            (await client.GetAsync(MePath)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            client.DefaultRequestHeaders.Remove("Remote-User");
            client.DefaultRequestHeaders.Add("Remote-User", "alice");
            client.DefaultRequestHeaders.Remove(ProxyConfiguration.KeyHeader);
            (await client.GetAsync(MePath)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        });

    [Test]
    public async Task Custom_Oidc_Exchanges_Code_And_Maps_Only_The_Signed_Identity()
    {
        const string issuer = "https://id.example.test/realms/home";
        using var rsa = RSA.Create(2048);
        var signing = new RsaSecurityKey(rsa) { KeyId = "test" };
        var parameters = rsa.ExportParameters(false);
        string? nonce = null;
        var subject = "unmapped";
        using var handler = new StubHttpMessageHandler(req => StubHttpMessageHandler.Json(JsonSerializer.Serialize(req.Path switch
        {
            "/realms/home/.well-known/openid-configuration" => (object)new
            {
                issuer, authorization_endpoint = issuer + "/authorize", jwks_uri = issuer + "/keys", token_endpoint = issuer + "/token"
            },
            "/realms/home/keys" => new { keys = new[] { new { kid = "test", kty = "RSA", use = "sig",
                n = Base64UrlEncoder.Encode(parameters.Modulus!), e = Base64UrlEncoder.Encode(parameters.Exponent!) } } },
            "/realms/home/token" when req.Body!.Contains("code_verifier=") => new
            {
                access_token = "access", token_type = "Bearer",
                id_token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
                {
                    Audience = "froststream", Issuer = issuer, SigningCredentials = new(signing, SecurityAlgorithms.RsaSha256),
                    Claims = new Dictionary<string, object> { ["sub"] = subject, ["nonce"] = nonce! }
                })
            },
            _ => throw new InvalidOperationException(req.Path)
        })));
        await WithBrowser(async client =>
        {
            var oidc = new AuthenticationEdit(await Admin(client), LoginMode.Oidc, true,
                [Owner with { OidcIdentity = "subject-1" }], Oidc: new(Issuer: issuer, Origin: client.BaseAddress!.GetLeftPart(UriPartial.Authority)),
                ClientSecret: Password);
            (await client.PutAsJsonAsync(SettingsPath, oidc)).EnsureSuccessStatusCode();
            (await client.PostAsync(SignInPath + "/undo", null)).EnsureSuccessStatusCode();
            (await client.GetFromJsonAsync<AuthMeResponse>(MePath))!.LoginMode.ShouldBe(LoginMode.None);
            oidc = oidc with { Revision = await Admin(client) };
            (await client.PutAsJsonAsync(SettingsPath, oidc)).EnsureSuccessStatusCode();
            async Task<string> Login()
            {
                var login = await client.GetAsync("/auth/login?returnTo=/library");
                var location = login.Headers.Location!;
                location.GetLeftPart(UriPartial.Path).ShouldBe(issuer + "/authorize");
                var query = QueryHelpers.ParseQuery(location.Query);
                query["code_challenge_method"].ToString().ShouldBe("S256");
                nonce = query["nonce"];
                var callback = QueryHelpers.AddQueryString(ProfileOidc.Callback, "state", query["state"].ToString()) + "&code=test";
                return (await client.GetAsync(callback)).Headers.Location!.ToString();
            }

            (await Login()).ShouldBe("/signin?error=mapping");
            (await client.GetAsync(MePath)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            subject = "subject-1";
            (await Login()).ShouldBe("/library");
            (await client.GetFromJsonAsync<AuthMeResponse>(MePath))!.Profile.Subject.ShouldBe(AuthConstants.SingleUserSubject);
            var revision = await Admin(client);
            (await client.PostAsync(SignInPath + "/undo", null)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            var gateway = oidc with { Revision = revision, Oidc = oidc.Oidc! with { Gateway = true }, ClientSecret = null };
            (await client.PutAsJsonAsync(SettingsPath, gateway)).EnsureSuccessStatusCode();
            (await client.PostAsJsonAsync(SignInPath, new SignInInput("Admin"))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await Login()).ShouldStartWith("/signin?returnTo=");
            (await client.GetAsync(MePath)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await client.PostAsJsonAsync(SignInPath, new SignInInput("Admin"))).EnsureSuccessStatusCode();
            (await client.GetFromJsonAsync<AuthMeResponse>(MePath))!.Profile.Subject.ShouldBe(AuthConstants.SingleUserSubject);
        }, handler);
    }
}
