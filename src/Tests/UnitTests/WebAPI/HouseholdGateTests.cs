using System.Reflection;
using System.Security.Claims;
using FrostStream.ApplicationContracts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using NSubstitute;
using Shared.Auth;
using Shared.Deployment;
using Shared.Messaging;
using Shouldly;
using TUnit.Core;
using WebAPI.Auth;
using WebAPI.Features.Household;
using WebAPI.Features.Media.Controllers;

namespace UnitTests.WebAPI;

public sealed class HouseholdGateTests
{
    [Test]
    public async Task Restricted_Accounts_Need_An_Approved_Item_And_An_Active_Slice()
    {
        var media = Guid.NewGuid();
        var bus = Substitute.For<IMessageBus>();
        var client = new HouseholdClient(bus, new EphemeralDataProtectionProvider());
        var gate = new HouseholdGate(context =>
        {
            context.Response.StatusCode = 204;
            return Task.CompletedTask;
        }, new DeploymentOptions(DeploymentMode.Full));
        var child = new HouseholdMember("child", "Child", true, [media]);
        SocialResult? reply = new(Self:child);
        bus.RequestAsync<SocialCommand, SocialResult>("household.command",
            Arg.Is<SocialCommand>(x => x.Subject == "child" && x.Input.Action == "gate"),
            Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<SocialResult?>(reply));
        async Task<int> Status(string endpoint, Guid id)
        {
            var context = new DefaultHttpContext();
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(AuthConstants.SubjectClaim,"child")],"test"));
            context.SetEndpoint(new Endpoint(null,new EndpointMetadataCollection(
                new ControllerActionDescriptor { ControllerTypeInfo=typeof(MediaWatchController).GetTypeInfo() },
                new EndpointAttribute(endpoint)), "test"));
            context.Request.RouteValues["mediaGuid"] = id;
            await gate.InvokeAsync(context,client);
            return context.Response.StatusCode;
        }
        (await Status(EndpointIds.MediaStream, media)).ShouldBe(403);
        (await Status(EndpointIds.MediaThumbnail, media)).ShouldBe(204);
        (await Status(EndpointIds.MediaThumbnail, Guid.NewGuid())).ShouldBe(403);
        reply = new(Self:child with { Watching=media });
        (await Status(EndpointIds.MediaStream, media)).ShouldBe(204);
        (await Status(EndpointIds.MediaHlsManifest, media)).ShouldBe(403);
        (await Status(EndpointIds.Archive, media)).ShouldBe(403);
        reply = null;
        (await Status(EndpointIds.MediaStream, media)).ShouldBe(503);
    }
}
