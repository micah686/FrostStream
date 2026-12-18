using System.Security.Claims;
using FrostStream.ApplicationContracts;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shared.Messaging;
using Shouldly;
using WebAPI.Auth;

namespace UnitTests.WebAPI.Auth;

public sealed class IdentityResolverTests
{
    private static IdentityResolver Resolver(IMessageBus bus, string issuer) =>
        new(bus, Options.Create(new FrostStreamAuthOptions { Authority = issuer }));

    [Test]
    public async Task No_response_never_falls_back_to_the_external_subject()
    {
        var client = Resolver(Substitute.For<IMessageBus>(), "https://example.test/");
        await Should.ThrowAsync<InvalidOperationException>(() => client.ResolveAsync("raw", default));
        await Should.ThrowAsync<InvalidOperationException>(() => client.ReverseAsync("local", default));
    }

    [Test]
    public void Display_claims_and_foreign_issuers_are_never_binding_keys()
    {
        var bus = Substitute.For<IMessageBus>();
        var client = Resolver(bus, "https://example.test/");
        var identity = new ClaimsIdentity([new Claim("iss", "https://example.test/"),
            new Claim(ClaimTypes.Name, "owner"), new Claim(ClaimTypes.NameIdentifier, "owner"),
            new Claim("email", "owner@example.test")], "test");
        Should.Throw<InvalidOperationException>(() => { _ = client.ResolveSignInAsync(identity, default); });
        identity.AddClaim(new Claim("sub", "raw"));
        Should.Throw<InvalidOperationException>(() =>
        {
            _ = Resolver(bus, "https://EXAMPLE.test/").ResolveSignInAsync(identity, default);
        });
        bus.ReceivedCalls().ShouldBeEmpty();
    }
}
