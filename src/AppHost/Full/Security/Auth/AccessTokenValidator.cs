using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace WebAPI.Auth;

public interface IAccessTokenValidator
{
    Task<ClaimsIdentity> ValidateAsync(string accessToken, string expectedSubject, CancellationToken cancellationToken,
        string? refreshedIdToken = null);
}

/// <summary>Validates BFF access tokens with the exact configuration used by JwtBearer.</summary>
public sealed class AccessTokenValidator(IOptionsMonitor<JwtBearerOptions> optionsMonitor, IOptions<FrostStreamAuthOptions> auth)
    : IAccessTokenValidator
{
    public async Task<ClaimsIdentity> ValidateAsync(string accessToken, string expectedSubject, CancellationToken cancellationToken,
        string? refreshedIdToken = null)
    {
        var raw = await ValidateSignedAsync(accessToken, auth.Value.Audience, cancellationToken);
        RauthyPrincipalFactory.ValidateClaims(raw, auth.Value, expectedSubject);
        if (refreshedIdToken is { Length: > 0 })
        {
            var id = await ValidateSignedAsync(refreshedIdToken, auth.Value.ClientId, cancellationToken);
            if (id.FindFirst("typ")?.Value != "Id" || id.FindFirst("azp")?.Value != auth.Value.ClientId ||
                id.FindFirst("sub")?.Value != expectedSubject || id.FindFirst("iss")?.Value != auth.Value.Authority)
                throw new SecurityTokenValidationException("Unexpected refreshed identity.");
        }
        return raw;
    }

    private async Task<ClaimsIdentity> ValidateSignedAsync(string token, string audience, CancellationToken cancellationToken)
    {
        var options = optionsMonitor.Get(JwtBearerDefaults.AuthenticationScheme);
        var parameters = options.TokenValidationParameters.Clone();
        parameters.ValidAudience = audience;
        parameters.ValidAudiences = [audience];

        if (options.ConfigurationManager is not null)
        {
            var configuration = await options.ConfigurationManager.GetConfigurationAsync(cancellationToken);
            if (configuration.Issuer != auth.Value.Authority)
                throw new SecurityTokenValidationException("Unexpected discovery issuer.");

            parameters.IssuerSigningKeys = configuration.SigningKeys;
        }

        foreach (var handler in options.TokenHandlers)
        {
            var result = await handler.ValidateTokenAsync(token, parameters);
            if (result.IsValid && result.ClaimsIdentity is not null)
            {
                return result.ClaimsIdentity;
            }
        }

        throw new SecurityTokenValidationException("The OIDC token failed validation.");
    }
}
