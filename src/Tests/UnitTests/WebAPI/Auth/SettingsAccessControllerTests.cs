using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using Shouldly;
using TUnit.Core;
using WebAPI.Auth;
using WebAPI.Features.Auth.Controllers;

namespace UnitTests.WebAPI.Auth;

public sealed class SettingsAccessControllerTests
{
    [Test]
    public async Task SettingsVisibilityUsesTheCurrentPrincipalsEndpointGrants()
    {
        var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "viewer")], "test"));
        var context = new DefaultHttpContext { User = caller };
        var authorization = Substitute.For<IAuthorizationService>();
        var grants = new HashSet<string>
        {
            EndpointPolicy.PolicyName(EndpointIds.UserNotesList),
            EndpointPolicy.PolicyName(EndpointIds.MetadataList),
            EndpointPolicy.PolicyName(EndpointIds.WorkersList)
        };
        authorization.AuthorizeAsync(caller, context, Arg.Any<string>())
            .Returns(call => grants.Contains(call.ArgAt<string>(2))
                ? AuthorizationResult.Success() : AuthorizationResult.Failed());
        var controller = new SettingsAccessController(authorization)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };

        var result = await controller.Get();

        var sections = result.Result.ShouldBeOfType<OkObjectResult>()
            .Value.ShouldBeOfType<SettingsAccessResponse>().Sections;
        sections.ShouldContain("workers");
        sections.ShouldContain("notes");
        sections.ShouldNotContain("rules");
        sections.ShouldNotContain("storage");

        grants.Add(EndpointPolicy.PolicyName(EndpointIds.UserNotesUpsert));
        result = await controller.Get();
        result.Result.ShouldBeOfType<OkObjectResult>()
            .Value.ShouldBeOfType<SettingsAccessResponse>().Sections.ShouldContain("rules");
    }
}
