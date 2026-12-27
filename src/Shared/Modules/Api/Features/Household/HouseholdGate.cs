using Microsoft.AspNetCore.Mvc.Controllers;
using Shared.Auth;
using Shared.Deployment;
using WebAPI.Auth;

namespace WebAPI.Features.Household;

public sealed class HouseholdGate(RequestDelegate next, DeploymentOptions deployment)
{
    public async Task InvokeAsync(HttpContext context, HouseholdClient client)
    {
        var endpoint = context.GetEndpoint();
        var action = endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>();
        var type = action?.ControllerTypeInfo.AsType();
        if ((deployment.Mode == DeploymentMode.Lite && BrowserSettings.From(context)?.LocalDefault == true) || type == null || type == typeof(SystemInfo.SystemCapabilitiesController) ||
            (type.Namespace == typeof(WebAPI.Features.Auth.Controllers.AuthController).Namespace &&
             type != typeof(WebAPI.Features.Auth.Controllers.AuthenticationSettingsController)) ||
            (type == typeof(HouseholdController) && action!.ActionName is not ("Open" or "Shared")) ||
            AuthConstants.FindSubject(context.User) is not { } subject)
        {
            await next(context);
            return;
        }
        var result = await client.Send(new(subject, new("gate")), context.RequestAborted);
        if (result?.Self == null)
        {
            context.Response.StatusCode = 503;
            return;
        }
        if (!result.Self.Child)
        {
            await next(context);
            return;
        }

        // A restricted account has no alternate library, HLS, cast, export or administration path.
        var id = endpoint!.Metadata.GetMetadata<EndpointAttribute>()?.EndpointId;
        if (id is not (EndpointIds.MediaStream or EndpointIds.MediaCaption or EndpointIds.MediaCaptions or EndpointIds.MediaThumbnail)
            || !Guid.TryParse(context.Request.RouteValues["mediaGuid"]?.ToString(), out var media)
            || result.Self.Approved?.Contains(media) != true ||
            (id == EndpointIds.MediaStream && result.Self.Watching != media))
        {
            context.Response.StatusCode = 403;
            return;
        }
        context.Response.Headers.CacheControl = "private, no-store";
        if (id == EndpointIds.MediaStream && result.Self.Remaining is int seconds)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds + 12));
            using var registration = timeout.Token.Register(context.Abort);
            await next(context);
            return;
        }
        await next(context);
    }
}
