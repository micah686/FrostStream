using System.Globalization;
using System.Text.Json;
using DataBridge.Persistence;
using FrostStream.ApplicationContracts;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shared.Messaging;
using static DataBridge.ApplicationDataReaderExtensions;

namespace DataBridge.Statistics;

public sealed class ViewingInsightsConsumer(
    ApplicationDatabase database,
    IMessageBus bus,
    IClock clock,
    ILogger<ViewingInsightsConsumer> logger) : SubscriptionBackgroundService
{
    private const string QueueGroup = "databridge-viewing-insights";
    private const int MinuteMs = 60_000;

    protected override async Task RegisterSubscriptionsAsync(CancellationToken stoppingToken)
    {
        await SubscribeAsync<ViewingActivityRequest>(bus, ViewingInsightsSubjects.Record, RecordAsync, QueueGroup, stoppingToken);
        await SubscribeAsync<ViewingInsightsRequest>(bus, ViewingInsightsSubjects.Get, GetAsync, QueueGroup, stoppingToken);
    }

    private async Task RecordAsync(IMessageContext<ViewingActivityRequest> context)
    {
        var request = context.Message;
        var now = clock.GetCurrentInstant().ToUnixTimeMilliseconds() / MinuteMs;
        var minutes = request.Minutes;
        if (string.IsNullOrWhiteSpace(request.OwnerSubject) || request.OwnerSubject.Length > 255
            || request.MediaGuid == Guid.Empty || request.SessionId == Guid.Empty || minutes is not { Length: > 0 and <= 16 }
            || minutes.Any(row => row is null || row.Minute < now - 1440 || row.Minute > now + 1
                || row.WatchedMs is < 0 or > MinuteMs || row.SavedMs is < 0 or > 86_400_000
                || (row.WatchedMs == 0 && row.SavedMs == 0))
            || minutes.Select(row => row.Minute).Distinct().Count() != minutes.Length)
        {
            await context.RespondAsync(new ViewingActivityResponse(false, Invalid: true));
            return;
        }

        try
        {
            await using var command = database.CreateCommand(database.Sql("ViewingInsights.Record"));
            command.Parameters.AddWithValue("owner", request.OwnerSubject);
            command.Parameters.AddWithValue("media", request.MediaGuid);
            command.Parameters.AddWithValue("session", request.SessionId);
            command.Parameters.AddWithValue("minutes", JsonSerializer.Serialize(minutes));

            await command.ExecuteNonQueryAsync();
            await context.RespondAsync(new ViewingActivityResponse(true));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to record viewing activity.");
            await context.RespondAsync(new ViewingActivityResponse(false));
        }
    }

    private async Task GetAsync(IMessageContext<ViewingInsightsRequest> context)
    {
        var request = context.Message;
        var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(request.TimeZone);
        if (zone is null || request.Days is < 1 or > 90 || request.OwnerSubject is { Length: > 255 })
        {
            await context.RespondAsync(new ViewingInsightsResponse(null, Invalid: true));
            return;
        }

        try
        {
            await context.RespondAsync(new ViewingInsightsResponse(await ReadAsync(request, zone)));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to read viewing insights.");
            await context.RespondAsync(new ViewingInsightsResponse(null));
        }
    }

    private async Task<ViewingInsightsDto> ReadAsync(ViewingInsightsRequest request, DateTimeZone zone)
    {
        var now = clock.GetCurrentInstant();
        var firstDate = now.InZone(zone).Date.PlusDays(1 - request.Days);
        var firstMinute = zone.AtLeniently(firstDate.AtMidnight()).ToInstant().ToUnixTimeMilliseconds() / MinuteMs;
        var heatmap = Enumerable.Range(0, 7).Select(_ => new long[24]).ToArray();
        var trend = new long[request.Days];
        var sessions = new Dictionary<(string Owner, Guid Media, Guid Session), long>();
        var videos = new Dictionary<(string Owner, string Id), VideoActivity>();
        var channelTimes = new Dictionary<(string Owner, string Id), ViewedItem>();
        var watched = 0L;
        var saved = 0L;

        using (var command = database.CreateCommand(database.Sql("ViewingInsights.Activity")))
        {
            SetScope(command, request.OwnerSubject);
            command.Parameters.AddWithValue("start", firstMinute);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var minute = GetInt64(reader, "minute");
                var local = Instant.FromUnixTimeMilliseconds(minute * MinuteMs).InZone(zone);
                var day = Period.Between(firstDate, local.Date, PeriodUnits.Days).Days;
                if (day < 0 || day >= trend.Length)
                    continue;

                saved += GetInt32(reader, "saved_ms");
                var elapsed = GetInt32(reader, "watched_ms");
                if (elapsed == 0)
                    continue;

                watched += elapsed;
                heatmap[(int)local.DayOfWeek - 1][local.Hour] += elapsed;
                trend[day] += elapsed;

                var owner = GetString(reader, "owner_subject");
                var media = GetGuid(reader, "media_guid");
                var id = media.ToString("N");
                var session = (owner, media, GetGuid(reader, "session_id"));
                sessions[session] = sessions.GetValueOrDefault(session) + elapsed;

                if (!videos.TryGetValue((owner, id), out var video))
                {
                    var channel = GetNullableInt64(reader, "account_id")?.ToString(CultureInfo.InvariantCulture);
                    video = new VideoActivity(GetNullableString(reader, "title") ?? "Untitled video", channel,
                        GetNullableString(reader, "account_name"), GetNullableString(reader, "description"),
                        GetNullableString(reader, "platform"), GetBoolean(reader, "completed"));
                    videos.Add((owner, id), video);
                }
                video.WatchedMs += elapsed;
                if (video.ChannelId is { } channelId)
                    AddTime(channelTimes, (owner, channelId), video.ChannelName ?? channelId, elapsed);
            }
        }

        var preferences = new Dictionary<(string Owner, string Id), LibraryPreference>();
        var follows = new Dictionary<(string Owner, string Id), LibraryPreference>();
        var rules = new Dictionary<string, List<TagRule>>();
        var scheduled = new ViewingCompletion(0, 0);
        var watchLater = new ViewingCompletion(0, 0);
        using (var command = database.CreateCommand(database.Sql("ViewingInsights.Notes")))
        {
            SetScope(command, request.OwnerSubject);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                if (!TryReadPreference(GetString(reader, "note"), out var preference))
                    continue;
                var key = (GetString(reader, "owner_subject"), GetString(reader, "target_id"));
                var completed = GetBoolean(reader, "completed");
                switch (GetString(reader, "target_type"))
                {
                    case "library-video":
                        preferences[key] = preference;
                        if (preference.ScheduledAt is { } due && due <= now.ToDateTimeOffset())
                            scheduled = AddCompletion(scheduled, completed);
                        break;
                    case "library-channel":
                        follows[key] = preference with { Name = GetNullableString(reader, "account_name") ?? key.Item2 };
                        break;
                    case "library-rule" when preference.Rule is { } rule:
                        if (!rules.TryGetValue(key.Item1, out var ownerRules))
                            rules[key.Item1] = ownerRules = [];
                        ownerRules.Add(rule);
                        break;
                    case "watch-later":
                        watchLater = AddCompletion(watchLater, completed);
                        break;
                }
            }
        }

        var tags = new Dictionary<string, ViewedItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, video) in videos)
        {
            var videoTags = preferences.GetValueOrDefault(key)?.Tags ?? [];
            var inherited = video.ChannelId is { } channelId ? follows.GetValueOrDefault((key.Owner, channelId))?.Tags : null;
            var automatic = (rules.GetValueOrDefault(key.Owner) ?? [])
                .Where(rule => rule.Matches(video)).Select(rule => rule.Tag);
            foreach (var tag in videoTags.Concat(inherited ?? []).Concat(automatic).Distinct(StringComparer.OrdinalIgnoreCase))
                AddTime(tags, tag, tag, video.WatchedMs);
        }

        var followed = follows.Where(item => item.Value.Followed).ToArray();
        var rarelyWatched = followed
            .GroupBy(item => item.Key.Id)
            .Select(group => new ViewingRanking(group.Key, group.First().Value.Name!,
                group.Sum(item => channelTimes.GetValueOrDefault(item.Key)?.WatchedMs ?? 0)))
            .Where(item => item.WatchedMs < 300_000)
            .OrderBy(item => item.WatchedMs).ThenBy(item => item.Name).Take(10).ToArray();

        var durationBuckets = new int[5];
        foreach (var elapsed in sessions.Values)
        {
            var bucket = elapsed switch { < MinuteMs => 0, < 5 * MinuteMs => 1, < 15 * MinuteMs => 2, < 30 * MinuteMs => 3, _ => 4 };
            durationBuckets[bucket]++;
        }

        return new ViewingInsightsDto(watched, saved, videos.Count, videos.Values.Count(video => video.Completed),
            sessions.Count, heatmap,
            trend.Select((elapsed, index) => new ViewingTrend(firstDate.PlusDays(index).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), elapsed)).ToArray(),
            Rank(videos.Select(item => new ViewingRanking(item.Key.Id, item.Value.Name, item.Value.WatchedMs))),
            Rank(channelTimes.Select(item => new ViewingRanking(item.Key.Id, item.Value.Name, item.Value.WatchedMs))),
            Rank(tags.Select(item => new ViewingRanking(item.Key, item.Value.Name, item.Value.WatchedMs))),
            durationBuckets, followed.Length, followed.Count(item => channelTimes.ContainsKey(item.Key)), rarelyWatched,
            scheduled, watchLater, request.IncludeUsers ? await ReadUsersAsync() : []);
    }

    private static void SetScope(System.Data.Common.DbCommand command, string? owner)
    {
        command.Parameters.AddWithValue("all_users", owner is null);
        command.Parameters.AddWithValue("owner", owner ?? "");
    }

    private async Task<ViewingUser[]> ReadUsersAsync()
    {
        var users = new List<ViewingUser>();
        await using var command = database.CreateCommand(database.Sql("ViewingInsights.Users"));
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            users.Add(new ViewingUser(GetString(reader, "authentik_subject_id"), GetString(reader, "display_name")));
        return users.ToArray();
    }

    private static void AddTime<TKey>(Dictionary<TKey, ViewedItem> totals, TKey id, string name, long elapsed)
        where TKey : notnull
    {
        if (!totals.TryGetValue(id, out var item))
        {
            item = new ViewedItem(name);
            totals.Add(id, item);
        }
        item.WatchedMs += elapsed;
    }

    private static ViewingRanking[] Rank(IEnumerable<ViewingRanking> items) => items
        .GroupBy(item => item.Id)
        .Select(group => group.First() with { WatchedMs = group.Sum(item => item.WatchedMs) })
        .OrderByDescending(item => item.WatchedMs).ThenBy(item => item.Name).ThenBy(item => item.Id).Take(10).ToArray();

    private static ViewingCompletion AddCompletion(ViewingCompletion current, bool completed)
        => new(current.Total + 1, current.Completed + (completed ? 1 : 0));

    private static bool TryReadPreference(string note, out LibraryPreference preference)
    {
        preference = new LibraryPreference();
        try
        {
            using var document = JsonDocument.Parse(note);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;

            var tags = root.TryGetProperty("tags", out var values) && values.ValueKind == JsonValueKind.Array
                ? values.EnumerateArray().Where(tag => tag.ValueKind == JsonValueKind.String)
                    .Select(tag => tag.GetString()!.Trim()).Where(tag => tag.Length is > 0 and <= 60).ToArray()
                : [];
            var followed = root.TryGetProperty("followed", out var follow) && follow.ValueKind == JsonValueKind.True;
            var scheduledAt = root.TryGetProperty("scheduledAt", out var date) && date.ValueKind == JsonValueKind.String
                && date.TryGetDateTimeOffset(out var due) ? due : (DateTimeOffset?)null;
            var rule = ReadTagRule(root);
            preference = new LibraryPreference(tags, followed, scheduledAt, Rule: rule);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static TagRule? ReadTagRule(JsonElement root)
    {
        static string? ReadText(JsonElement root, string property)
            => root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()?.Trim()
                : null;

        if (ReadText(root, "action") != "tag")
            return null;

        var field = ReadText(root, "field");
        var text = ReadText(root, "text");
        var tag = ReadText(root, "tag");
        return field is not null && text is { Length: > 0 } && tag is { Length: > 0 and <= 60 }
            ? new TagRule(field, text, tag)
            : null;
    }

    private sealed record LibraryPreference(string[]? Tags = null, bool Followed = false,
        DateTimeOffset? ScheduledAt = null, string? Name = null, TagRule? Rule = null);

    private sealed record TagRule(string Field, string Text, string Tag)
    {
        public bool Matches(VideoActivity video)
        {
            var value = Field switch
            {
                "title" => video.Name,
                "description" => video.Description,
                "creator" => video.ChannelName,
                "platform" => video.Platform,
                _ => null
            };
            return value?.Contains(Text, StringComparison.OrdinalIgnoreCase) == true;
        }
    }

    private class ViewedItem(string name)
    {
        public string Name { get; } = name;
        public long WatchedMs { get; set; }
    }

    private sealed class VideoActivity(string name, string? channelId, string? channelName,
        string? description, string? platform, bool completed) : ViewedItem(name)
    {
        public string? ChannelId { get; } = channelId;
        public string? ChannelName { get; } = channelName;
        public string? Description { get; } = description;
        public string? Platform { get; } = platform;
        public bool Completed { get; } = completed;
    }
}
