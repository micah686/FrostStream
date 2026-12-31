namespace DataBridge.Persistence.Schema;

internal static class PersonalTagSchema
{
    public static string CreateSql(PersistenceProvider provider)
    {
        var sqlite = provider == PersistenceProvider.Sqlite;
        var prefix = sqlite ? "metadata_" : "metadata.";
        var media = sqlite ? "media_media" : "media.media";
        var guid = sqlite ? "TEXT" : "UUID";
        return $"""
            CREATE TABLE IF NOT EXISTS {prefix}personal_tags (
                owner_subject TEXT NOT NULL,
                tag_id TEXT NOT NULL,
                name TEXT NOT NULL,
                name_key TEXT NOT NULL,
                color TEXT NOT NULL,
                PRIMARY KEY (owner_subject, tag_id),
                UNIQUE (owner_subject, name_key)
            );
            CREATE TABLE IF NOT EXISTS {prefix}personal_tag_videos (
                owner_subject TEXT NOT NULL,
                tag_id TEXT NOT NULL,
                media_guid {guid} NOT NULL REFERENCES {media}(media_guid) ON DELETE CASCADE,
                PRIMARY KEY (owner_subject, media_guid, tag_id),
                FOREIGN KEY (owner_subject, tag_id) REFERENCES {prefix}personal_tags(owner_subject, tag_id) ON DELETE CASCADE
            );
            CREATE TABLE IF NOT EXISTS {prefix}personal_tag_channels (
                owner_subject TEXT NOT NULL,
                tag_id TEXT NOT NULL,
                account_id BIGINT NOT NULL REFERENCES {prefix}accounts(id) ON DELETE CASCADE,
                PRIMARY KEY (owner_subject, account_id, tag_id),
                FOREIGN KEY (owner_subject, tag_id) REFERENCES {prefix}personal_tags(owner_subject, tag_id) ON DELETE CASCADE
            );
            CREATE TABLE IF NOT EXISTS {prefix}personal_tag_rules (
                owner_subject TEXT NOT NULL,
                rule_id TEXT NOT NULL,
                tag_id TEXT NOT NULL,
                field TEXT NOT NULL,
                pattern TEXT NOT NULL,
                PRIMARY KEY (owner_subject, rule_id),
                FOREIGN KEY (owner_subject, tag_id) REFERENCES {prefix}personal_tags(owner_subject, tag_id) ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS ix_personal_tag_videos_target ON {prefix}personal_tag_videos(media_guid);
            CREATE INDEX IF NOT EXISTS ix_personal_tag_channels_target ON {prefix}personal_tag_channels(account_id);
            """;
    }
}
