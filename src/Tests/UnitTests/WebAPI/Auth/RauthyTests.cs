using System.Net;
using System.Security.Claims;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Shouldly;
using TUnit.Core;
using WebAPI.Auth;

namespace UnitTests.WebAPI.Auth;

public class RauthyTests
{
    private const string Issuer = "https://issuer.test/auth/v1/";

    [Test]
    public void Refresh_Must_Keep_The_Same_External_Subject()
    {
        var auth = new FrostStreamAuthOptions { Authority = Issuer };
        var identity = new ClaimsIdentity([
            new Claim("iss", Issuer), new Claim("sub", "ABC"), new Claim("typ", "Bearer"),
            new Claim("azp", auth.ClientId), new Claim("aud", auth.Audience)
        ], "test");
        RauthyPrincipalFactory.ValidateClaims(identity, auth, "ABC").ShouldBe("ABC");
        Should.Throw<SecurityTokenValidationException>(() => RauthyPrincipalFactory.ValidateClaims(identity, auth, "abc"));
    }

    [Test]
    public async Task Directory_Follows_Cursor_And_Returns_Only_Stable_Identifiers()
    {
        var handler = new StubHttpMessageHandler(r =>
        {
            if (r.Path.EndsWith("/users/AbC"))
                return StubHttpMessageHandler.Json("""{"id":"AbC","enabled":true,"given_name":"Kim","email":"kim@example.test"}""");
            if (r.Uri.Query.Contains("continuation_token=second"))
                return StubHttpMessageHandler.Json("""[{"id":"AbC","email":"kim@example.test"}]""");
            var first = StubHttpMessageHandler.Json("[]", HttpStatusCode.PartialContent);
            first.Headers.Add("x-continuation-token", "second");
            return first;
        });
        var resolver = Substitute.For<IIdentityResolver>();
        resolver.ResolveAsync("AbC", default).Returns("local");
        resolver.ReverseAsync("local", default).Returns("AbC");
        var directory = Directory(handler, resolver);
        var user = (await directory.SearchAsync("user", "kim", default)).Single();
        user.Id.ShouldBe("local");
        (await directory.ResolveUserNamesAsync(["local"], default))["local"].ShouldBe("Kim");
        handler.Requests.Count.ShouldBe(4);
    }

    [Test]
    public async Task Suggestions_Are_Bounded_And_Exclude_Invalid_Ids()
    {
        var handler = new StubHttpMessageHandler(r => r.Path.EndsWith("/groups")
            ? StubHttpMessageHandler.Json(System.Text.Json.JsonSerializer.Serialize(
                new[] { "group:bad", "group#bad", "group bad" }.Concat(Enumerable.Range(0, 20).Select(i => "group" + i))
                    .Select(name => new { name })))
            : StubHttpMessageHandler.Json("{}", HttpStatusCode.ServiceUnavailable));
        var directory = Directory(handler, Substitute.For<IIdentityResolver>());
        (await directory.SearchAsync("group", "g", default)).ShouldBeEmpty();
        handler.Requests.ShouldBeEmpty();
        var matches = await directory.SearchAsync("group", "group", default);
        matches.Select(g => g.Id).ShouldBe(Enumerable.Range(0, 10).Select(i => "group" + i));
        (await directory.SearchAsync("user", "kim", default)).ShouldBeEmpty();
    }

    private static RauthyDirectoryService Directory(StubHttpMessageHandler handler, IIdentityResolver resolver)
    {
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(Arg.Any<string>()).Returns(_ =>
            new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri(Issuer) });
        return new(clients, Options.Create(new RauthyOptions { DirectoryApiKey = "directory$test" }),
            resolver, NullLogger<RauthyDirectoryService>.Instance);
    }
}
