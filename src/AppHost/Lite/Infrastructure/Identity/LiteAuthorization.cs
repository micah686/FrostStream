using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shared.Auth;
using WebAPI.Features.Media;

namespace WebAPI.Auth;

internal sealed class LiteSecurityPipeline : IApiSecurityPipeline
{
    public void Configure(WebApplication app) => app.UseMiddleware<CsrfProtectionMiddleware>();
}

internal sealed class LitePermissionHandler : AuthorizationHandler<FrostStreamPermissionRequirement>
{
    private static readonly HashSet<string> ViewerObjects = EndpointCatalog.Endpoints
        .Where(BrowserRoles.ViewerEndpoint).Select(e => AuthConstants.EndpointObject(e.Id)).ToHashSet();

    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, FrostStreamPermissionRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated == true &&
            (context.User.HasClaim(AuthConstants.GroupsClaim, "admins") || ViewerObjects.Contains(requirement.ObjectRef)))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

public sealed class LiteMediaAccessChecker : IMediaAccessChecker
{
    public Task<IActionResult?> CheckWatchAccessAsync(ClaimsPrincipal? user, Guid mediaGuid, CancellationToken cancellationToken)
    {
        var scope = user?.FindFirst(CastTokenClaims.MediaGuid)?.Value;
        return Task.FromResult<IActionResult?>(scope != null && (!Guid.TryParse(scope, out var id) || id != mediaGuid)
            ? new StatusCodeResult(403) : null);
    }
}
