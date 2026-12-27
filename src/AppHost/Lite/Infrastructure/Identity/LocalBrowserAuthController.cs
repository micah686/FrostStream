using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebAPI.Auth;
namespace FrostStream.Lite.Infrastructure;
[ApiController, Route("auth")]
public sealed class LocalBrowserAuthController : ControllerBase
{
    [HttpGet("login"), AllowAnonymous]
    public IActionResult Login(string? returnTo = null, string? redirectTo = null) => ProfileAuthentication.Login(HttpContext, LocalReturnPath.Normalize(returnTo ?? redirectTo));
    [HttpPost("logout"), Authorize(Policy = AuthPolicies.Authenticated)]
    public Task<IActionResult> Logout() => ProfileAuthentication.LogoutAsync(HttpContext);
}
