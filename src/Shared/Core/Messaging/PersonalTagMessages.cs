namespace Shared.Messaging;

public enum PersonalTagOperation { List, SaveTag, DeleteTag, SaveRule, DeleteRule, ReadTarget, Assign }

public sealed record PersonalTag(string Id, string Name, string Color);
public sealed record PersonalTagRule(string Id, string TagId, string Field, string Pattern);
public sealed record AppliedPersonalTag(string Id, string Name, string Color, bool Manual, bool Inherited, bool Automatic);

public sealed record PersonalTagRequest(
    string Owner, PersonalTagOperation Operation, string? Id = null, string? Name = null, string? Color = null,
    string? TagId = null, string? Field = null, string? Pattern = null,
    Guid[]? Videos = null, long[]? Channels = null, bool Add = false)
{
    public const string Subject = "databridge.personal-tags.request";
}

public sealed record PersonalTagResponse(
    string? Error = null, int Status = 200, PersonalTag? Tag = null,
    IReadOnlyList<PersonalTag>? Tags = null, IReadOnlyList<PersonalTagRule>? Rules = null,
    IReadOnlyList<AppliedPersonalTag>? Applied = null);
