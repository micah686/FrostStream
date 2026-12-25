namespace DataBridge.Persistence.Queries;

internal static class ViewingInsightsQueries
{
    public static IReadOnlyDictionary<string, ProviderQuery> Statements { get; } = new Dictionary<string, ProviderQuery>
    {
        ["ViewingInsights.Record"] = new(
            Record("media.viewing_minutes", "media.media", """
                SELECT "Minute" AS minute, "WatchedMs" AS watched_ms, "SavedMs" AS saved_ms
                FROM jsonb_to_recordset(CAST(@minutes AS jsonb)) AS batch("Minute" bigint, "WatchedMs" integer, "SavedMs" integer)
                """),
            Record("media_viewing_minutes", "media_media", """
                SELECT json_extract(value, '$.Minute') AS minute,
                       json_extract(value, '$.WatchedMs') AS watched_ms,
                       json_extract(value, '$.SavedMs') AS saved_ms
                FROM json_each(@minutes)
                """)),
        ["ViewingInsights.Activity"] = new(
            Activity("media.viewing_minutes", "metadata.media_metadata", "metadata.accounts", "media.watch_states"),
            Activity("media_viewing_minutes", "metadata_media_metadata", "metadata_accounts", "media_watch_states")),
        ["ViewingInsights.Notes"] = new(
            Notes("notes.user_notes", "metadata.accounts", "media.watch_states", "replace(CAST(w.media_guid AS text), '-', '')"),
            Notes("notes_user_notes", "metadata_accounts", "media_watch_states", "CAST(w.media_guid AS text)")),
        ["ViewingInsights.Users"] = new(
            "SELECT authentik_subject_id, display_name FROM auth.froststream_users ORDER BY display_name, authentik_subject_id",
            "SELECT authentik_subject_id, display_name FROM auth_froststream_users ORDER BY display_name, authentik_subject_id")
    };

    // Each batch uses cumulative per-minute totals. Repeated and out-of-order requests are safe.
    private static string Record(string minutes, string media, string batch) => $$"""
        INSERT INTO {{minutes}} AS existing (owner_subject, media_guid, session_id, minute, watched_ms, saved_ms)
        SELECT @owner, @media, @session, incoming.minute, incoming.watched_ms, incoming.saved_ms
        FROM ({{batch}}) incoming
        WHERE EXISTS (SELECT 1 FROM {{media}} WHERE media_guid = @media)
        ON CONFLICT (owner_subject, media_guid, session_id, minute) DO UPDATE SET
            watched_ms = CASE WHEN excluded.watched_ms > existing.watched_ms THEN excluded.watched_ms ELSE existing.watched_ms END,
            saved_ms = CASE WHEN excluded.saved_ms > existing.saved_ms THEN excluded.saved_ms ELSE existing.saved_ms END
        """;

    private static string Activity(string minutes, string metadata, string accounts, string watchStates) => $$"""
        SELECT v.owner_subject, v.media_guid, v.session_id, v.minute, v.watched_ms, v.saved_ms,
               m.title, m.description, m.account_id, a.account_name, a.platform,
               COALESCE(w.completed, false) AS completed
        FROM {{minutes}} v
        LEFT JOIN {{metadata}} m ON m.media_guid = v.media_guid
        LEFT JOIN {{accounts}} a ON a.id = m.account_id
        LEFT JOIN {{watchStates}} w ON w.media_guid = v.media_guid AND w.owner_subject = v.owner_subject
        WHERE v.minute >= @start AND (@all_users OR v.owner_subject = @owner)
        """;

    private static string Notes(string notes, string accounts, string watchStates, string normalizedGuid) => $$"""
        SELECT n.owner_subject, n.target_type, n.target_id, n.note, a.account_name,
               COALESCE(w.completed, false) AS completed
        FROM {{notes}} n
        LEFT JOIN {{accounts}} a ON n.target_type = 'library-channel' AND CAST(a.id AS text) = n.target_id
        LEFT JOIN {{watchStates}} w ON n.target_type IN ('library-video', 'watch-later')
            AND w.owner_subject = n.owner_subject
            AND {{normalizedGuid}} = n.target_id
        WHERE n.target_type IN ('library-channel', 'library-video', 'library-rule', 'watch-later')
            AND (@all_users OR n.owner_subject = @owner)
        """;
}
