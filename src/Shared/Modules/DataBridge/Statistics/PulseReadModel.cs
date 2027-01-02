using System.Globalization;
using DataBridge.Persistence;
using Shared.Messaging;

namespace DataBridge.Statistics;

internal sealed class PulseReadModel(ApplicationDatabase database)
{
    private bool Sqlite => database.Provider == PersistenceProvider.Sqlite;
    private string MediaTable(string name) => Sqlite ? $"media_{name}" : $"media.{name}";
    private string MetadataTable(string name) => Sqlite ? $"metadata_{name}" : $"metadata.{name}";
    private string Epoch(string column) => Sqlite ? $"({column} / 1000000)" : $"EXTRACT(EPOCH FROM {column})";
    private string Payload(string field) => Sqlite ? $"json_extract(p.payload, '$.{field}')" : $"(p.payload::jsonb ->> '{field}')";

    private string ScheduledMediaGuid => Sqlite
        ? $"REPLACE({Payload("MediaGuid")}, '-', '')"
        : Payload("MediaGuid");

    public async Task RecordAsync(ViewingActivityRequest request)
    {
        await using var command = database.CreateCommand($"""
            INSERT INTO {MediaTable("viewing_activity")}
                (owner_subject, event_id, session_id, media_guid, occurred_at, watched_seconds, sponsor_seconds, completed)
            VALUES (@owner, @event, @session, @media, @time, @watched, @sponsor, @completed)
            ON CONFLICT (owner_subject, event_id) DO NOTHING
            """);
        command.Parameters.AddWithValue("owner", request.Owner);
        command.Parameters.AddWithValue("event", request.Sample.EventId);
        command.Parameters.AddWithValue("session", request.Sample.SessionId);
        command.Parameters.AddWithValue("media", request.MediaGuid);
        command.Parameters.AddWithValue("time", request.Sample.OccurredAt);
        command.Parameters.AddWithValue("watched", request.Sample.WatchedSeconds);
        command.Parameters.AddWithValue("sponsor", request.Sample.SponsorSeconds);
        command.Parameters.AddWithValue("completed", request.Sample.Completed);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<PulseStatistics> ReadAsync(PulseRequest request)
    {
        var scope = request.Owner is null ? "1 = 1" : "owner_subject = @owner";
        var watchStates = MediaTable("watch_states");
        var activity = MediaTable("viewing_activity");
        var metadata = MetadataTable("media_metadata");
        var accounts = MetadataTable("accounts");
        var tagVideos = MetadataTable("personal_tag_videos");
        var tagChannels = MetadataTable("personal_tag_channels");
        var tags = MetadataTable("personal_tags");
        var library = MetadataTable("personal_library");
        var users = database.Table("auth.froststream_users");
        var profiles = request.IncludeProfiles ? $"""
            UNION ALL
            SELECT 'profile', p.owner_subject, COALESCE(MAX(u.display_name), p.owner_subject), 0, 0 FROM (
                SELECT authentik_subject_id AS owner_subject FROM {users}
                UNION SELECT owner_subject FROM {watchStates}
                UNION SELECT owner_subject FROM {activity}
                UNION SELECT owner_subject FROM {library} WHERE kind IN ('follow', 'schedule')
            ) p LEFT JOIN {users} u ON u.authentik_subject_id = p.owner_subject
            GROUP BY p.owner_subject
            """ : "";

        await using var command = database.CreateCommand($"""
            WITH samples AS (
                SELECT * FROM {activity}
                WHERE {scope} AND occurred_at >= @from AND occurred_at <= @to
            ), played AS (
                SELECT owner_subject, media_guid, SUM(watched_seconds) AS seconds
                FROM samples WHERE watched_seconds > 0 GROUP BY owner_subject, media_guid
            ), recent AS (
                SELECT owner_subject, media_guid FROM samples WHERE watched_seconds > 0 OR completed
                UNION
                SELECT owner_subject, media_guid FROM {watchStates}
                WHERE {scope} AND {Epoch("last_played_at")} >= @from
                  AND (completed OR position_seconds > 0)
            ), finished AS (
                SELECT DISTINCT owner_subject, media_guid FROM samples WHERE completed
            ), watched_channels AS (
                SELECT r.owner_subject, m.account_id
                FROM recent r JOIN {metadata} m ON m.media_guid = r.media_guid
                GROUP BY r.owner_subject, m.account_id
            ), channel_time AS (
                SELECT p.owner_subject, m.account_id, SUM(p.seconds) AS seconds
                FROM played p JOIN {metadata} m ON m.media_guid = p.media_guid
                GROUP BY p.owner_subject, m.account_id
            ), follow_engagement AS (
                SELECT a.id, a.account_name, COALESCE(t.seconds, 0) AS seconds,
                    CASE WHEN w.account_id IS NULL THEN 0 ELSE 1 END AS engaged
                FROM (SELECT * FROM {library} WHERE {scope} AND kind = 'follow') f
                JOIN {accounts} a ON CAST(a.id AS TEXT) = f.entry_id
                LEFT JOIN watched_channels w ON w.owner_subject = f.owner_subject AND w.account_id = a.id
                LEFT JOIN channel_time t ON t.owner_subject = f.owner_subject AND t.account_id = a.id
            ), schedules AS (
                SELECT p.owner_subject, {ScheduledMediaGuid} AS media_guid,
                       CAST({Payload("ScheduledFor")} AS BIGINT) AS due
                FROM {library} p WHERE {scope} AND kind = 'schedule'
            ), sessions AS (
                SELECT SUM(watched_seconds) AS seconds FROM samples WHERE watched_seconds > 0
                GROUP BY owner_subject, media_guid, session_id
            ), tag_matches AS (
                SELECT p.owner_subject, p.media_guid, p.seconds, v.tag_id
                FROM played p JOIN {tagVideos} v ON v.owner_subject = p.owner_subject AND v.media_guid = p.media_guid
                UNION
                SELECT p.owner_subject, p.media_guid, p.seconds, c.tag_id
                FROM played p JOIN {metadata} m ON m.media_guid = p.media_guid
                JOIN {tagChannels} c ON c.owner_subject = p.owner_subject AND c.account_id = m.account_id
            )
            SELECT 'time' AS kind, '', '', COALESCE(SUM(watched_seconds), 0) AS value,
                   COALESCE(SUM(sponsor_seconds), 0) AS extra FROM samples
            UNION ALL
            SELECT 'completion', '', '', COUNT(*),
                   COALESCE(SUM(CASE WHEN w.completed OR f.media_guid IS NOT NULL THEN 1 ELSE 0 END), 0)
            FROM recent r
            LEFT JOIN {watchStates} w ON w.owner_subject = r.owner_subject AND w.media_guid = r.media_guid
            LEFT JOIN finished f ON f.owner_subject = r.owner_subject AND f.media_guid = r.media_guid
            UNION ALL
            SELECT 'subscriptions', '', '', COUNT(*), COALESCE(SUM(engaged), 0) FROM follow_engagement
            UNION ALL
            SELECT 'schedule', '', '', COUNT(*),
                   COALESCE(SUM(CASE WHEN {Epoch("w.watched_at")} >= s.due OR EXISTS (
                       SELECT 1 FROM samples a WHERE a.owner_subject = s.owner_subject
                         AND LOWER(CAST(a.media_guid AS TEXT)) = s.media_guid
                         AND a.completed AND a.occurred_at >= s.due
                   ) THEN 1 ELSE 0 END), 0)
            FROM schedules s LEFT JOIN {watchStates} w
                ON w.owner_subject = s.owner_subject AND LOWER(CAST(w.media_guid AS TEXT)) = s.media_guid
            WHERE s.due BETWEEN @from AND @to
            UNION ALL
            SELECT 'hour', CAST(occurred_at / 3600 AS TEXT), '', SUM(watched_seconds), 0
            FROM samples WHERE watched_seconds > 0 GROUP BY occurred_at / 3600
            UNION ALL
            SELECT 'duration', CAST(bucket AS TEXT), '', COUNT(*), 0 FROM (
                SELECT CASE WHEN seconds < 300 THEN 0 WHEN seconds < 900 THEN 1
                            WHEN seconds < 1800 THEN 2 WHEN seconds < 3600 THEN 3 ELSE 4 END AS bucket
                FROM sessions
            ) durations GROUP BY bucket
            UNION ALL
            SELECT 'videos', id, label, seconds, 0 FROM (
                SELECT CAST(p.media_guid AS TEXT) AS id, COALESCE(m.title, 'Untitled video') AS label, SUM(p.seconds) AS seconds
                FROM played p JOIN {metadata} m ON m.media_guid = p.media_guid
                GROUP BY p.media_guid, m.title ORDER BY seconds DESC, id LIMIT 8
            ) top_videos
            UNION ALL
            SELECT 'channels', id, label, seconds, 0 FROM (
                SELECT CAST(a.id AS TEXT) AS id, a.account_name AS label, SUM(t.seconds) AS seconds
                FROM channel_time t JOIN {accounts} a ON a.id = t.account_id
                GROUP BY a.id, a.account_name ORDER BY seconds DESC, id LIMIT 8
            ) top_channels
            UNION ALL
            SELECT 'tags', id, label, seconds, 0 FROM (
                SELECT t.name_key AS id, MIN(t.name) AS label, SUM(m.seconds) AS seconds
                FROM tag_matches m JOIN {tags} t ON t.owner_subject = m.owner_subject AND t.tag_id = m.tag_id
                GROUP BY t.name_key ORDER BY seconds DESC, id LIMIT 8
            ) top_tags
            UNION ALL
            SELECT 'rare', id, label, seconds, 0 FROM (
                SELECT CAST(id AS TEXT) AS id, account_name AS label, SUM(seconds) AS seconds
                FROM follow_engagement GROUP BY id, account_name
                HAVING SUM(seconds) < 300 ORDER BY seconds, id LIMIT 8
            ) rare_channels
            {profiles}
            """);
        command.Parameters.AddWithValue("from", request.From);
        command.Parameters.AddWithValue("to", request.To);
        if (request.Owner is not null)
            command.Parameters.AddWithValue("owner", request.Owner);

        var rankings = new Dictionary<string, List<PulseRanking>>
        {
            ["videos"] = [], ["channels"] = [], ["tags"] = [], ["rare"] = []
        };
        var totals = new Dictionary<string, (double Value, double Extra)>();
        var profileList = new List<PulseProfile>();
        var heatmap = new double[7 * 24];
        var durations = new long[5];
        var days = new double[(request.To - request.From) / 86400 + 1];

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var kind = reader.GetString(0);
            var id = reader.GetString(1);
            var value = Convert.ToDouble(reader.GetValue(3), CultureInfo.InvariantCulture);
            if (rankings.TryGetValue(kind, out var ranking))
            {
                if (kind == "videos")
                    id = Guid.Parse(id).ToString();
                ranking.Add(new(id, reader.IsDBNull(2) ? id : reader.GetString(2), value));
                continue;
            }

            switch (kind)
            {
                case "hour":
                    var hour = long.Parse(id, CultureInfo.InvariantCulture) * 3600;
                    var instant = DateTimeOffset.FromUnixTimeSeconds(hour);
                    heatmap[((int)instant.DayOfWeek + 6) % 7 * 24 + instant.Hour] += value;
                    days[(hour - request.From) / 86400] += value;
                    break;
                case "duration":
                    durations[int.Parse(id, CultureInfo.InvariantCulture)] = (long)value;
                    break;
                case "profile":
                    profileList.Add(new(id, reader.GetString(2)));
                    break;
                default:
                    totals[kind] = (value, Convert.ToDouble(reader.GetValue(4), CultureInfo.InvariantCulture));
                    break;
            }
        }

        var trend = days.Select((seconds, index) => new PulseBucket(request.From + index * 86400L, seconds)).ToArray();
        return new(
            totals["time"].Value, totals["time"].Extra,
            (long)totals["completion"].Value, (long)totals["completion"].Extra,
            (long)totals["subscriptions"].Value, (long)totals["subscriptions"].Extra,
            (long)totals["schedule"].Value, (long)totals["schedule"].Extra,
            rankings["channels"].OrderByDescending(item => item.Seconds).ToArray(),
            rankings["videos"].OrderByDescending(item => item.Seconds).ToArray(),
            rankings["tags"].OrderByDescending(item => item.Seconds).ToArray(),
            rankings["rare"].OrderBy(item => item.Seconds).ToArray(),
            trend, heatmap, durations, profileList.OrderBy(profile => profile.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(profile => profile.Subject, StringComparer.Ordinal).ToArray());
    }
}
