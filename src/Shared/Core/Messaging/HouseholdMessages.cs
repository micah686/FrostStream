namespace Shared.Messaging;

public sealed record SocialInput(string Action, Guid Media = default, Guid Playlist = default,
    string? Target = null, string? Text = null, string? Code = null, int Minutes = 0,
    Guid[]? Approved = null, bool Enabled = false, bool Download = false, bool Play = true,
    double Position = 0, double Speed = 1, bool Playing = false);

public sealed record SocialCommand(string Subject, SocialInput Input, bool Manager = false,
    string? UnlockVersion = null, string? Verifier = null);

public sealed record HouseholdMember(string Subject, string Name, bool Child = false, Guid[]? Approved = null,
    int Minutes = 0, int? Remaining = null, int Requested = 0, Guid? Watching = null, Guid[]? Sessions = null);

public sealed record SharedLink(string Id, string Owner, string Label, Guid[] Media, long Expires,
    bool Play, bool Download, bool Password);

public sealed record Suggestion(string Id, Guid Media, string From, string Message, long Sent);
public sealed record RoomLine(string Name, string Text, long Sent);
public sealed record RoomView(string Code, Guid Media, bool Host, bool Playing, double Position,
    double Speed, string[] People, RoomLine[] Chat, long Revision);

public sealed record SocialResult(string? Error = null, HouseholdMember? Self = null, string? Language = null,
    HouseholdMember[]? Members = null, Suggestion[]? Inbox = null, RoomView? Room = null,
    SharedLink[]? Links = null, bool Sharing = false, bool Locked = false, bool PinSet = false,
    string? Secret = null, string? Version = null, string? Verifier = null, Guid[]? Items = null);
