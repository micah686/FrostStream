using System.Security.Claims;
using FrostStream.ApplicationContracts;
using Microsoft.Extensions.Options;
using Shared.Messaging;

namespace WebAPI.Auth;

/// <summary>Shared by validated sign-ins and verified directory grants, including before first login.</summary>
public interface IIdentityResolver
{
    Task<string> ResolveSignInAsync(ClaimsIdentity validated, CancellationToken ct);
    Task<string> ResolveAsync(string externalSubject, CancellationToken ct);
    Task<string> ReverseAsync(string subjectId, CancellationToken ct);
}

public sealed class IdentityResolver(IMessageBus bus, IOptions<FrostStreamAuthOptions> options) : IIdentityResolver
{
    private readonly string issuer = options.Value.Authority;

    public Task<string> ResolveSignInAsync(ClaimsIdentity validated, CancellationToken ct)
    {
        // Never use a display claim, a mapped NameIdentifier, or a different issuer as a link.
        var raw = validated.FindAll("sub").SingleOrDefault()?.Value;
        if (!validated.IsAuthenticated || validated.FindAll("iss").SingleOrDefault()?.Value != issuer ||
            string.IsNullOrWhiteSpace(raw))
            throw new InvalidOperationException("The validated identity lacks a trusted issuer and subject.");
        return ResolveAsync(raw, ct);
    }

    public Task<string> ResolveAsync(string externalSubject, CancellationToken ct) =>
        RequestAsync(IdentitySubjects.Resolve, new ResolveIdentityRequest(issuer, externalSubject), ct);

    public Task<string> ReverseAsync(string subjectId, CancellationToken ct) =>
        RequestAsync(IdentitySubjects.Reverse, new ReverseIdentityRequest(issuer, subjectId), ct);

    private async Task<string> RequestAsync<T>(string topic, T request, CancellationToken ct)
    {
        var response = await bus.RequestAsync<T, IdentityResponse>(topic, request, TimeSpan.FromSeconds(10), ct);
        return !string.IsNullOrWhiteSpace(response?.Value)
            ? response.Value
            : throw new InvalidOperationException("No verified identity binding is available.");
    }
}
