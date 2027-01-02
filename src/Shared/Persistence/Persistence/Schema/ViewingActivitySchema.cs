namespace DataBridge.Persistence.Schema;

internal static class ViewingActivitySchema
{
    public static string CreateSql(PersistenceProvider provider)
    {
        var sqlite = provider == PersistenceProvider.Sqlite;
        var table = sqlite ? "media_viewing_activity" : "media.viewing_activity";
        var media = sqlite ? "media_media" : "media.media";
        var guid = sqlite ? "TEXT" : "UUID";
        return $"""
            CREATE TABLE IF NOT EXISTS {table} (
                owner_subject TEXT NOT NULL,
                event_id {guid} NOT NULL,
                session_id {guid} NOT NULL,
                media_guid {guid} NOT NULL REFERENCES {media}(media_guid) ON DELETE CASCADE,
                occurred_at BIGINT NOT NULL,
                watched_seconds DOUBLE PRECISION NOT NULL,
                sponsor_seconds DOUBLE PRECISION NOT NULL,
                completed BOOLEAN NOT NULL,
                PRIMARY KEY (owner_subject, event_id)
            );
            CREATE INDEX IF NOT EXISTS ix_viewing_activity_owner_time ON {table}(owner_subject, occurred_at);
            CREATE INDEX IF NOT EXISTS ix_viewing_activity_time ON {table}(occurred_at);
            CREATE INDEX IF NOT EXISTS ix_viewing_activity_media ON {table}(media_guid);
            """;
    }
}
