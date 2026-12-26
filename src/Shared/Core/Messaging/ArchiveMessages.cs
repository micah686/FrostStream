namespace Shared.Messaging;

public sealed record ArchiveItem(string Url, string? Title, double? Seconds, DateOnly? Published, string? LiveStatus)
{
    public string? ProviderId { get; init; }
    public bool IsShort { get; init; }

    public bool Removed(HashSet<string> keys) =>
        keys.Contains(Url) || (ProviderId != null && keys.Contains(ProviderId));

    public string Kind => LiveStatus switch
    {
        "IsLive" or "IsUpcoming" => "live",
        "WasLive" or "PostLive" => "replay",
        _ => IsShort || Url.Contains("/shorts/", StringComparison.OrdinalIgnoreCase) ? "short" : "video"
    };

    public static DateOnly? Date(DateOnly? upload, long? timestamp)
        => upload ?? (timestamp is >= 0 and <= 253402300799
            ? DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(timestamp.Value).UtcDateTime) : null);
}

public sealed record ArchiveRule(string Required = "", string Excluded = "", double? Minimum = null,
    double? Maximum = null, DateOnly? From = null, DateOnly? Until = null, string Kind = "",
    int[]? Days = null, int Minute = 0, bool Adaptive = false)
{
    private static string[] Phrases(string value) =>
        value.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public bool Matches(ArchiveItem item)
    {
        bool Contains(string phrase) => item.Title?.Contains(phrase, StringComparison.OrdinalIgnoreCase) == true;
        return (Kind == "" || item.Kind == Kind)
            && (Minimum is null || item.Seconds >= Minimum)
            && (Maximum is null || item.Seconds <= Maximum)
            && (From is null || item.Published >= From)
            && (Until is null || item.Published <= Until)
            && Phrases(Required).All(Contains) && !Phrases(Excluded).Any(Contains);
    }

    public bool CalendarDue(DateTime last, DateTime now)
    {
        var slot = now.Date.AddMinutes(Minute);
        if (slot > now) slot = slot.AddDays(-1);
        return Days?.Contains((int)slot.DayOfWeek) == true && last < slot;
    }

    public double Interval(double hours, int recent) => !Adaptive ? hours :
        recent >= 7 ? Math.Max(.5, hours / 2) : recent == 0 ? hours * 2 : hours;
}

public sealed record ArchiveRequest(string Action, string Key = "", ArchiveRule? Rule = null,
    int Days = 0, long LimitBytes = 0, bool Pause = false, string Language = "en");
public sealed record ArchiveResponse(string? Error = null, Dictionary<string,string>? Records = null,
    string[]? Sources = null, ArchiveItem[]? Matches = null, long Used = 0, int Sample = 0, string[]? Files = null);
public sealed record SubtitleRequest(string Url, string StorageKey, string Path, string Language);
public sealed record SubtitleResult(bool Success);

public sealed record ArchivePreviewRequest(string Source);
