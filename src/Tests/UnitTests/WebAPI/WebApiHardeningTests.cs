using System.Net;
using System.Net.Sockets;
using Shouldly;
using TUnit.Core;
using WebAPI.Auth;

namespace UnitTests.WebAPI;

public sealed class WebApiHardeningTests
{
    [Test]
    public void Multi_User_Mode_Requires_Bff_Settings()
    {
        var exception = Should.Throw<InvalidOperationException>(() =>
            WebApiHardening.ValidateStartup(
                new FrostStreamAuthOptions { Authority = "https://auth.example.test" },
                isProduction: false));

        exception.Message.ShouldContain("Auth:PublicOrigin");
    }

    [Test]
    [Arguments("https://issuer.test/application/o/froststream/", "froststream-api", "openid profile email groups")]
    [Arguments("https://issuer.test/auth/v1/", "froststream-bff", "openid profile email groups")]
    [Arguments("https://issuer.test/auth/v1/", "froststream-api", "openid profile email")]
    [Arguments("https://issuer.test/auth/v1/", "froststream-api", "openid profile email groups offline_access")]
    public void Full_Rejects_Incompatible_Provider_Settings(string issuer, string audience, string scopes)
    {
        var options = new FrostStreamAuthOptions
        {
            Authority = issuer, PublicOrigin = "https://app.test", ClientSecret = "test",
            Audience = audience, Scopes = scopes
        };
        Should.Throw<InvalidOperationException>(() => WebApiHardening.ValidateStartup(options, false));
    }

    [Test]
    public void Multi_User_Development_Settings_Are_Accepted()
    {
        Should.NotThrow(() =>
            WebApiHardening.ValidateStartup(
                ValidMultiUserOptions(),
                isProduction: false));
    }

    [Test]
    public void Multi_User_Mode_Rejects_Invalid_Public_Authority()
    {
        var options = new FrostStreamAuthOptions
        {
            Authority = "http://localhost:25100/auth/v1/",
            PublicAuthority = "not-a-uri",
            PublicOrigin = "http://localhost:25000",
            ClientId = "froststream-bff",
            ClientSecret = "test-secret",
            Scopes = "openid profile email groups"
        };

        var exception = Should.Throw<InvalidOperationException>(() =>
            WebApiHardening.ValidateStartup(options, isProduction: false));

        exception.Message.ShouldContain("Auth:PublicAuthority");
    }

    [Test]
    public void Production_Multi_User_Mode_Requires_Secure_Cookies()
    {
        var options = new FrostStreamAuthOptions
        {
            Authority = "https://auth.example.test/auth/v1/",
            PublicAuthority = "https://auth.example.test/auth/v1/",
            PublicOrigin = "https://froststream.example.test",
            ClientId = "froststream-bff",
            ClientSecret = "test-secret",
            Scopes = "openid profile email groups",
            DataProtectionKeysPath = "/keys"
        };

        var exception = Should.Throw<InvalidOperationException>(() =>
            WebApiHardening.ValidateStartup(options, isProduction: true));

        exception.Message.ShouldContain("Auth:SecureCookies");
    }

    [Test]
    [Arguments("/library", "/library")]
    [Arguments("/watch/abc?from=home", "/watch/abc?from=home")]
    [Arguments("//evil.example/path", "/profile")]
    [Arguments("https://evil.example/path", "/profile")]
    [Arguments("/ok\r\nLocation: https://evil.example", "/profile")]
    public void Return_Path_Is_Restricted_To_A_Local_Absolute_Path(string value, string expected)
    {
        LocalReturnPath.Normalize(value).ShouldBe(expected);
    }

    [Test]
    public void Compose_backchannel_is_only_allowed_for_local_development()
    {
        var options = new FrostStreamAuthOptions
        {
            Authority = "http://localhost:31500/auth/v1/",
            PublicAuthority = "http://localhost:31500/auth/v1/",
            PublicOrigin = "http://localhost:31501",
            LoopbackBackchannel = "http://rauthy:8080",
            RequireHttpsMetadata = false,
            ClientSecret = "test"
        };
        WebApiHardening.ValidateStartup(options, false);
        Should.Throw<InvalidOperationException>(() => WebApiHardening.ValidateStartup(options, true))
            .Message.ShouldContain("LoopbackBackchannel");
    }

    [Test]
    public async Task Transport_mapping_preserves_public_host_and_rejects_other_destinations()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var auth = new FrostStreamAuthOptions
        {
            Authority = "http://localhost:31500/auth/v1/",
            LoopbackBackchannel = $"http://{listener.LocalEndpoint}"
        };
        using var client = new HttpClient(IssuerBackchannel.Create(auth));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var response = client.GetStringAsync(auth.Authority + "oidc/certs", timeout.Token);
        using var connection = await listener.AcceptTcpClientAsync(timeout.Token);
        await using var stream = connection.GetStream();
        using var reader = new StreamReader(stream);
        (await reader.ReadLineAsync(timeout.Token)).ShouldBe("GET /auth/v1/oidc/certs HTTP/1.1");
        (await reader.ReadLineAsync(timeout.Token)).ShouldBe("Host: localhost:31500");
        await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nOK"u8.ToArray(), timeout.Token);
        (await response).ShouldBe("OK");
        await Should.ThrowAsync<HttpRequestException>(() => client.GetStringAsync("http://localhost:31501/", timeout.Token));
    }

    private static FrostStreamAuthOptions ValidMultiUserOptions() => new()
    {
        Authority = "http://localhost:25100/auth/v1/",
        PublicOrigin = "http://localhost:25000",
        ClientId = "froststream-bff",
        ClientSecret = "test-secret",
        Scopes = "openid profile email groups"
    };
}
