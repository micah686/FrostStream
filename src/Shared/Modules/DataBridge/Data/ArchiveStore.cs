using System.Text.Json;
using DataBridge.Persistence;
using Microsoft.EntityFrameworkCore;
using Shared.Messaging;
using Shared.Downloads;

namespace DataBridge.Data;

internal sealed class ArchiveStore(DataBridgeDbContext db)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private DbSet<ArchiveRecord> Rows => db.Set<ArchiveRecord>();

    public async Task Initialize(CancellationToken ct = default)
    {
        if (db.Database.IsRelational())
            await db.Database.ExecuteSqlRawAsync(db.Sql("Archive.Initialize"), ct);
    }

    public async Task<T?> Read<T>(string key, CancellationToken ct = default) where T : class
    {
        var row = await Rows.FindAsync([key], ct);
        return row == null ? null : JsonSerializer.Deserialize<T>(row.Value, Json);
    }

    public async Task Put(string key, object? value, CancellationToken ct = default)
    {
        var row = await Rows.FindAsync([key], ct);
        if (value == null)
        {
            if (row != null) Rows.Remove(row);
            return;
        }
        var payload = JsonSerializer.Serialize(value, Json);
        if (row == null) Rows.Add(new ArchiveRecord { Key = key, Value = payload });
        else row.Value = payload;
    }

    public static string Source(string url) => SourceUrlCanonicalizer.Canonicalize(url);

    public async Task<Dictionary<string, ArchiveRule>> Rules(CancellationToken ct)
    {
        var rows = await Rows.AsNoTracking().Where(x => x.Key.StartsWith("rule:")).ToListAsync(ct);
        return rows.ToDictionary(x => x.Key[5..], x => JsonSerializer.Deserialize<ArchiveRule>(x.Value, Json)!);
    }

    public async Task Remember(string source, IEnumerable<ArchiveItem> items, CancellationToken ct = default)
    {
        var key = "sample:" + Source(source);
        var previous = await Read<ArchiveItem[]>(key, ct) ?? [];
        await Put(key, items.Concat(previous).DistinctBy(x => x.Url).Take(500).ToArray(), ct);
    }

    public Task<long> Usage(CancellationToken ct = default) =>
        (from artifact in db.DownloadArtifacts
         join content in db.MediaContentIdVersions
             on new { artifact.StorageKey, artifact.StoragePath } equals new { content.StorageKey, content.StoragePath }
         where artifact.Status == DownloadArtifactStatus.Stored && artifact.Kind == UploadArtifactKind.Primary
         group artifact by new { artifact.StorageKey, artifact.StoragePath } into copies
         select copies.Max(x => x.SizeBytes) ?? 0).SumAsync(ct);

    public async Task<bool> Paused(CancellationToken ct = default) =>
        await Read<ArchiveRequest>("quota", ct) is { Pause: true, LimitBytes: > 0 } quota &&
        await Usage(ct) >= quota.LimitBytes;

    public async Task<HashSet<string>> Removed(CancellationToken ct = default) =>
        (await Rows.AsNoTracking().Where(x => x.Key.StartsWith("removed:"))
            .Select(x => x.Value).ToListAsync(ct))
            .SelectMany(x => JsonSerializer.Deserialize<string[]>(x, Json)!).ToHashSet();

    public static string Identity(string? provider, string? id) => $"{provider?.ToLowerInvariant()}:{id}";

    public async Task Suppress(Guid id, CancellationToken ct)
    {
        await Initialize(ct);
        var versions = await (from version in db.MediaSourceVersions
                              where version.MediaGuid == id
                              join job in db.DownloadJobs on version.LatestJobId equals job.JobId into jobs
                              from job in jobs.DefaultIfEmpty()
                              select new { version.Provider, version.SourceMediaId, Url = job == null ? null : job.SourceUrl })
            .ToListAsync(ct);
        var keys = new HashSet<string>();
        foreach (var version in versions)
        {
            if (version.Url != null) keys.Add(version.Url);
            if (version.SourceMediaId != null && version.Provider != null)
                keys.Add(Identity(version.Provider, version.SourceMediaId));
        }
        if (keys.Count > 0)
        {
            await Put("removed:" + id, keys, ct);
            // A cleared suppression should allow even an unchanged item on its next scan.
            var urls = versions.Select(x => x.Url).OfType<string>().ToArray();
            var ids = versions.Select(x => x.SourceMediaId).OfType<string>().ToArray();
            var candidates = await db.DiscoveredMedia.Where(x =>
                urls.Contains(x.CanonicalUrl) || ids.Contains(x.ExternalMediaId)).ToListAsync(ct);
            foreach (var item in candidates)
                if (keys.Contains(item.CanonicalUrl) || keys.Contains(Identity(item.Platform, item.ExternalMediaId))
                    || keys.Contains(Identity(item.Extractor, item.ExternalMediaId)))
                {
                    item.LastEnqueuedAt = null;
                    item.MetadataStatus = Shared.Database.MediaMetadataStatus.RefreshRequested;
                }
        }
        await Put("media:" + id, null, ct);
        await db.SaveChangesAsync(ct);
    }
}
