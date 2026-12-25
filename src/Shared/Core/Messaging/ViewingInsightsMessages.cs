namespace Shared.Messaging;

public static class ViewingInsightsSubjects
{
    public const string Record = "viewing-insights.record";
    public const string Get = "viewing-insights.get";
}

public sealed record ViewingMinute(long Minute, int WatchedMs, int SavedMs);
public sealed record ViewingActivityRequest(string OwnerSubject, Guid MediaGuid, Guid SessionId, ViewingMinute[] Minutes);
public sealed record ViewingActivityResponse(bool Success, bool Invalid = false);
public sealed record ViewingInsightsRequest(string? OwnerSubject, int Days, string TimeZone, bool IncludeUsers);

public sealed record ViewingInsightsResponse(ViewingInsightsDto? Insights, bool Invalid = false);
public sealed record ViewingInsightsDto(
    long WatchedMs,
    long SavedMs,
    int Videos,
    int CompletedVideos,
    int Sessions,
    long[][] Heatmap,
    ViewingTrend[] Trend,
    ViewingRanking[] VideosByTime,
    ViewingRanking[] ChannelsByTime,
    ViewingRanking[] TagsByTime,
    int[] SessionDurations,
    int FollowedChannels,
    int EngagedChannels,
    ViewingRanking[] RarelyWatchedChannels,
    ViewingCompletion Scheduled,
    ViewingCompletion WatchLater,
    ViewingUser[] Users);
public sealed record ViewingTrend(string Date, long WatchedMs);
public sealed record ViewingRanking(string Id, string Name, long WatchedMs);
public sealed record ViewingCompletion(int Total, int Completed);
public sealed record ViewingUser(string Subject, string Name);
