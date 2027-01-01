namespace DataBridge.Persistence.Schema;

internal static class PersonalLibrarySchema
{
    public static string CreateSql(PersistenceProvider provider)
    {
        var table = provider == PersistenceProvider.Sqlite ? "metadata_personal_library" : "metadata.personal_library";
        return $"""
            CREATE TABLE IF NOT EXISTS {table} (
                owner_subject TEXT NOT NULL,
                kind TEXT NOT NULL,
                entry_id TEXT NOT NULL,
                payload TEXT NOT NULL,
                PRIMARY KEY (owner_subject, kind, entry_id)
            );
            """;
    }
}
