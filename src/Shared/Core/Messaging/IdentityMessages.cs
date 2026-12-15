namespace Shared.Messaging;

public static class IdentitySubjects
{
    public const string Resolve = "fs.users.identity.resolve";
    public const string Reverse = "fs.users.identity.reverse";
}

/// <summary>Only for a validated token subject or an ID verified by the trusted directory.</summary>
public sealed record ResolveIdentityRequest(string Issuer, string ExternalSubject);
public sealed record ReverseIdentityRequest(string Issuer, string SubjectId);
public sealed record IdentityResponse(string? Value);
