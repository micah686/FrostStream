using WebAPI.Auth;
namespace FrostStream.Full.Security;
internal sealed class FullSecurityPipeline : IApiSecurityPipeline
{
    public void Configure(WebApplication app)
    {
        // Tokens issued from a bundled session must also belong to the current sign-in epoch.
        app.Use(async (context, next) =>
        {
            if (BrowserSettings.From(context) is { Bundled: true } settings &&
                context.User.Identity is System.Security.Claims.ClaimsIdentity { IsAuthenticated: true } identity)
                identity.AddClaim(new(ProfileAuthentication.EpochClaim, settings.Epoch.ToString()));
            await next(context);
        });
        app.UseMiddleware<CsrfProtectionMiddleware>();
    }
}
