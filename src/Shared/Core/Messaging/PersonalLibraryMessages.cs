namespace Shared.Messaging;

public sealed record PersonalLibraryEntry(
    string Kind, string Id, string? Name = null, string? Field = null, string? Pattern = null,
    string? Icon = null, string? Color = null, Guid? MediaGuid = null, double? Seconds = null,
    DateTimeOffset? CreatedAt = null, long? ScheduledFor = null);

public sealed record PersonalLibraryChange(PersonalLibraryEntry Entry, bool Remove = false);

public sealed record PersonalLibraryRequest(string Owner, PersonalLibraryChange[]? Changes = null)
{
    public const string Subject = "databridge.personal-library.request";
}

public sealed record PersonalLibraryResponse(PersonalLibraryEntry[]? Entries = null, string? Error = null, int Status = 200);
