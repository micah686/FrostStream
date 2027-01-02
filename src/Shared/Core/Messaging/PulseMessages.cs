namespace Shared.Messaging;

public sealed record ViewingActivitySample(
    Guid EventId, Guid SessionId, long OccurredAt, double WatchedSeconds, double SponsorSeconds, bool Completed = false);

public sealed record ViewingActivityRequest(string Owner, Guid MediaGuid, ViewingActivitySample Sample)
{
    public const string Subject = "databridge.statistics.viewing.record";
}

public sealed record ViewingActivityResponse(bool Success);

public sealed record PulseRequest(string? Owner, long From, long To, bool IncludeProfiles)
{
    public const string Subject = "databridge.statistics.pulse";
}

public sealed record PulseResponse(PulseStatistics? Statistics = null);

public sealed record PulseRanking(string Id, string Label, double Seconds);

public sealed record PulseProfile(string Subject, string Name);

public sealed record PulseBucket(long Start, double Seconds);

public sealed record PulseStatistics(
    double WatchedSeconds,
    double SponsorSeconds,
    long Videos,
    long Completed,
    long Subscriptions,
    long EngagedSubscriptions,
    long Scheduled,
    long CompletedSchedules,
    IReadOnlyList<PulseRanking> Channels,
    IReadOnlyList<PulseRanking> TopVideos,
    IReadOnlyList<PulseRanking> Tags,
    IReadOnlyList<PulseRanking> RareChannels,
    IReadOnlyList<PulseBucket> Trend,
    IReadOnlyList<double> Heatmap,
    IReadOnlyList<long> SessionDurations,
    IReadOnlyList<PulseProfile> Profiles);
