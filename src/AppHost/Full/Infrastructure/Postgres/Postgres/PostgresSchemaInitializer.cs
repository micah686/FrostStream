using System.Security.Cryptography;
using System.Text;
using Npgsql;
using Quartz;

namespace DataBridge.Persistence.Postgres;

/// <summary>Checksummed fresh-install catalog, applied atomically under database ownership.</summary>
internal sealed class PostgresSchemaInitializer(NpgsqlDataSource source) : IApplicationSchemaInitializer
{
    private static readonly string Sql = ReadBaseline();
    internal static readonly string Checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Sql)));
    private static string ReadBaseline()
    {
        using var stream = typeof(PostgresSchemaInitializer).Assembly.GetManifestResourceStream("FrostStream.Postgres.Baseline.sql")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
    public void Initialize(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = source.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "SET LOCAL lock_timeout='10s'; SELECT pg_advisory_xact_lock(70606001)";
        command.ExecuteNonQuery();
        command.CommandText = "SELECT to_regclass('public.froststream_installation_baseline') IS NOT NULL";
        var existing = (bool)command.ExecuteScalar()!;
        if (existing)
        {
            command.CommandText = "SELECT version,checksum FROM public.froststream_installation_baseline";
            using var reader = command.ExecuteReader();
            if (!reader.Read() || reader.GetInt32(0) != 1 || reader.GetString(1) != Checksum || reader.Read())
                throw new InvalidOperationException("PostgreSQL has an unknown or changed fresh-install baseline. Use a compatible application version.");
        }
        else
        {
            command.CommandText = "SELECT count(*) FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema','cleipnir')";
            if (Convert.ToInt64(command.ExecuteScalar()) != 0)
                throw new InvalidOperationException("PostgreSQL contains tables without the fresh-install baseline. Refusing to adopt existing state.");
            cancellationToken.ThrowIfCancellationRequested();
            command.CommandText = Sql; command.ExecuteNonQuery();
            command.CommandText = "CREATE TABLE public.froststream_installation_baseline(version integer PRIMARY KEY,checksum text NOT NULL); INSERT INTO public.froststream_installation_baseline VALUES(1,@checksum)";
            command.Parameters.AddWithValue("checksum", Checksum); command.ExecuteNonQuery(); command.Parameters.Clear();
            // Cron schedules must be relative to installation time, not baseline capture time.
            command.CommandText = "SELECT id,cron,timezone FROM scheduling.scheduled_tasks WHERE cron IS NOT NULL";
            var schedules = new List<(int Id, DateTimeOffset? Next)>();
            using (var reader = command.ExecuteReader())
                while (reader.Read()) schedules.Add((reader.GetInt32(0), CronExpression.Parse(reader.GetString(1))
                    .WithTimeZone(TimeZoneInfo.FindSystemTimeZoneById(reader.GetString(2))).GetNextValidTimeAfter(DateTimeOffset.UtcNow)));
            foreach (var schedule in schedules)
            {
                command.CommandText = "UPDATE scheduling.scheduled_tasks SET next_due_at=@next WHERE id=@id";
                command.Parameters.Clear(); command.Parameters.AddWithValue("id", schedule.Id);
                command.Parameters.AddWithValue("next", (object?)schedule.Next ?? DBNull.Value); command.ExecuteNonQuery();
            }
        }
        command.Parameters.Clear();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS media.viewing_minutes (
                owner_subject varchar(255) NOT NULL,
                media_guid uuid NOT NULL REFERENCES media.media(media_guid) ON DELETE CASCADE,
                session_id uuid NOT NULL,
                minute bigint NOT NULL,
                watched_ms integer NOT NULL CHECK (watched_ms BETWEEN 0 AND 60000),
                saved_ms integer NOT NULL CHECK (saved_ms BETWEEN 0 AND 86400000),
                PRIMARY KEY (owner_subject, media_guid, session_id, minute)
            );
            CREATE INDEX IF NOT EXISTS ix_viewing_minutes_minute ON media.viewing_minutes(minute);
            CREATE INDEX IF NOT EXISTS ix_viewing_minutes_media ON media.viewing_minutes(media_guid);
            -- Grants can precede the first session, so there is deliberately no local user FK.
            CREATE TABLE IF NOT EXISTS auth.external_identities (
                issuer varchar(512) COLLATE "C" NOT NULL CHECK (btrim(issuer) <> ''),
                external_sub varchar(255) COLLATE "C" NOT NULL CHECK (btrim(external_sub) <> ''),
                subject_id varchar(255) COLLATE "C" NOT NULL UNIQUE CHECK (btrim(subject_id) <> ''),
                enabled boolean NOT NULL,
                PRIMARY KEY (issuer, external_sub)
            );
            CREATE TABLE IF NOT EXISTS jobs.worker_capacities (
                worker_id text PRIMARY KEY,
                max_active_jobs integer NOT NULL CHECK (max_active_jobs BETWEEN 1 AND 32)
            );
            ALTER TABLE jobs.download_jobs ADD COLUMN IF NOT EXISTS assigned_worker_id text;
            CREATE INDEX IF NOT EXISTS ix_download_jobs_assigned_worker_id
                ON jobs.download_jobs(assigned_worker_id);
            CREATE TABLE IF NOT EXISTS jobs.collection_worker_leases (
                dispatch_id uuid PRIMARY KEY,
                worker_id text NOT NULL,
                group_id uuid,
                expires_at timestamp with time zone NOT NULL,
                released_at timestamp with time zone
            );
            CREATE INDEX IF NOT EXISTS ix_jobs_collection_worker_leases_worker_id_released_at_expires_at
                ON jobs.collection_worker_leases(worker_id, released_at, expires_at);
            """;
        command.ExecuteNonQuery();
        cancellationToken.ThrowIfCancellationRequested(); transaction.Commit();
    }
}
