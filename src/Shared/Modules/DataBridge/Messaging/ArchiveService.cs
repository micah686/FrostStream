using System.Text.RegularExpressions;
using DataBridge.Data;
using DataBridge.MediaStream;
using DataBridge.Persistence;
using FrostStream.ApplicationContracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shared.Messaging;

namespace DataBridge.Messaging;

internal sealed record MediaPolicy(long? Expires, bool Protected, long? DeletingUntil = null)
{
    public bool Eligible(long now) =>
        !Protected && Expires <= now && !(DeletingUntil > now);
}

internal sealed class ArchiveService(IMessageBus bus, IServiceScopeFactory scopes, IClock clock,
    ILogger<ArchiveService> logger) : SubscriptionBackgroundService
{
    protected override async Task RegisterSubscriptionsAsync(CancellationToken ct)
    {
        await SubscribeAsync<ArchiveRequest>(bus, "archive.manage", async context =>
        {
            try
            {
                using var scope = scopes.CreateScope();
                await context.RespondAsync(await Handle(scope.ServiceProvider, context.Message, ct));
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Archive operation failed");
                await context.RespondAsync(new ArchiveResponse("Archive operation failed."));
            }
        }, "archive", ct);
    }

    private async Task<ArchiveResponse> Handle(IServiceProvider services, ArchiveRequest request, CancellationToken ct)
    {
        var db = services.GetRequiredService<DataBridgeDbContext>();
        var store = new ArchiveStore(db);
        await store.Initialize(ct);
        var rows = db.Set<ArchiveRecord>();
        var key = request.Key.Trim();
        var rule = request.Rule;
        switch (request.Action)
        {
            case "list":
                return new(Records: await rows.Where(x => !x.Key.StartsWith("sample:"))
                    .ToDictionaryAsync(x => x.Key, x => x.Value, ct),
                    Sources: (await db.CreatorSources.Select(x => x.SourceUrl).ToArrayAsync(ct)).Select(ArchiveStore.Source).ToArray(),
                    Used: await store.Usage(ct));
            case "fetch":
            case "preview":
            case "save":
            case "disable":
                if (key.Length > 1800 || !Uri.TryCreate(key, UriKind.Absolute, out var url)
                    || url.Scheme is not ("http" or "https")) return new("Enter a source URL.");
                key = ArchiveStore.Source(key);
                if (request.Action == "disable")
                {
                    await store.Put("rule:" + key, null, ct);
                    break;
                }
                if (rule == null || rule.Required == null || rule.Excluded == null ||
                    rule.Minimum < 0 || rule.Maximum < 0 || rule.Minimum > rule.Maximum ||
                    rule.From > rule.Until || rule.Minute is < 0 or >= 1440 ||
                    rule.Days?.Any(day => day is < 0 or > 6) == true ||
                    rule.Kind is not ("" or "live" or "replay" or "short" or "video"))
                    return new("Check the rule ranges and schedule.");
                if (request.Action is "preview" or "fetch")
                {
                    var items = await store.Read<ArchiveItem[]>("sample:" + key, ct) ?? [];
                    if (request.Action == "fetch")
                    {
                        var fetched = await bus.RequestAsync<ArchivePreviewRequest, ArchiveResponse>(
                            "archive.preview", new(request.Key.Trim()), TimeSpan.FromMinutes(2), ct);
                        if (fetched?.Matches == null) return new("Unable to retrieve preview.");
                        items = fetched.Matches;
                    }
                    else if (items.Length == 0)
                    {
                        var sources = await db.CreatorSources.AsNoTracking().Select(x => new { x.Id, x.SourceUrl }).ToListAsync(ct);
                        var ids = sources.Where(x => ArchiveStore.Source(x.SourceUrl) == key).Select(x => x.Id).ToArray();
                        items = await db.DiscoveredMedia.Where(x => ids.Contains(x.CreatorSourceId))
                            .OrderByDescending(x => x.LastSeenAt).Take(500)
                            .Select(x => new ArchiveItem(x.CanonicalUrl, x.Title, x.DurationSeconds, null, x.LiveStatus))
                            .ToArrayAsync(ct);
                    }
                    var removed = await store.Removed(ct);
                    return new(Matches: items.Where(x => rule.Matches(x) && !x.Removed(removed)).ToArray(),
                        Sample: items.Length);
                }
                await store.Put("rule:" + key, rule, ct);
                break;
            case "quota":
                if (request.LimitBytes < 0) return new("Invalid limit.");
                await store.Put("quota", request.LimitBytes == 0 ? null : request, ct);
                break;
            case "clear":
                if (key == "*") rows.RemoveRange(await rows.Where(x => x.Key.StartsWith("removed:")).ToListAsync(ct));
                else if (Guid.TryParse(key, out var removedId)) await store.Put("removed:" + removedId, null, ct);
                else return new("Invalid removal record.");
                break;
            case "files":
            case "protect":
            case "unprotect":
            case "retain":
            case "subtitles":
                if (!Guid.TryParse(key, out var id) || !await db.Media.AnyAsync(x => x.MediaGuid == id, ct))
                    return new("Media GUID not found.");
                if (request.Action == "files")
                    return new(Files: await services.GetRequiredService<MediaDeleteExecutor>().PreviewFilesAsync(id, ct));
                if (request.Action == "subtitles") return await Subtitles(services, db, id, request.Language, ct);
                var policy = await store.Read<MediaPolicy>("media:" + id, ct) ?? new(null, false);
                if (policy.DeletingUntil > clock.GetCurrentInstant().ToUnixTimeSeconds())
                    return new("Retention deletion is already in progress.");
                if (request.Days is < 0 or > 36500) return new("Invalid retention period.");
                policy = request.Action == "retain"
                    ? policy with { Expires = request.Days == 0 ? null :
                        (clock.GetCurrentInstant() + Duration.FromDays(request.Days)).ToUnixTimeSeconds() }
                    : policy with { Protected = request.Action == "protect" };
                await store.Put("media:" + id, policy.Protected || policy.Expires != null ? policy : null, ct);
                break;
            default: return new("Unknown action.");
        }
        await db.SaveChangesAsync(ct);
        return new();
    }

    private async Task<ArchiveResponse> Subtitles(IServiceProvider services, DataBridgeDbContext db,
        Guid id, string language, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(language) || !Regex.IsMatch(language, @"\A[a-z]{2,3}(-[A-Za-z0-9]{2,6})?\z")) return new("Invalid language code.");
        var captions = services.GetRequiredService<IMediaCaptionReadService>();
        if (await captions.ResolveAsync(id, language, "subtitles", ct) != null)
            return new("This subtitle track already exists.");
        var source = await (from version in db.MediaSourceVersions
                            join job in db.DownloadJobs on version.LatestJobId equals job.JobId
                            join content in db.MediaContentIdVersions on version.MediaGuid equals content.MediaGuid
                            where version.MediaGuid == id
                            orderby content.VersionNum descending
                            select new { job.SourceUrl, content.StorageKey }).FirstOrDefaultAsync(ct);
        if (source == null || !Uri.TryCreate(source.SourceUrl, UriKind.Absolute, out var url)
            || url.Scheme is not ("http" or "https")) return new("No downloadable source.");
        var path = $"captions/{id:N}/{language}.vtt";
        var result = await bus.RequestAsync<SubtitleRequest, SubtitleResult>("archive.subtitles",
            new(source.SourceUrl, source.StorageKey, path, language), TimeSpan.FromMinutes(2), ct);
        if (result?.Success != true) return new("No subtitle file retrieved.");
        var data = services.GetRequiredService<ApplicationDatabase>();
        await using var command = data.CreateCommand(data.Sql("MetadataRepository.InsertCaptionsAsync.2"));
        command.Parameters.AddWithValue("media_guid", id);
        command.Parameters.AddWithValue("path", path);
        command.Parameters.AddWithValue("storage_key", source.StorageKey);
        command.Parameters.AddWithValue("type", "subtitles");
        command.Parameters.AddWithValue("lang", language);
        command.Parameters.AddWithValue("name", language);
        await command.ExecuteNonQueryAsync(ct);
        return new();
    }
}

internal sealed class ArchiveRetention(IServiceScopeFactory scopes, IClock clock,
    MediaDeleteExecutor executor, ILogger<ArchiveRetention> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<DataBridgeDbContext>();
                var store = new ArchiveStore(db);
                await store.Initialize(ct);
                var keys = await db.Set<ArchiveRecord>().Where(x => x.Key.StartsWith("media:"))
                    .Select(x => x.Key).ToListAsync(ct);
                foreach (var key in keys)
                {
                    var now = clock.GetCurrentInstant().ToUnixTimeSeconds();
                    var policy = await store.Read<MediaPolicy>(key, ct);
                    if (policy?.Eligible(now) != true) continue;

                    // Claim before file I/O. A concurrent protection edit or another
                    // retention worker changes the concurrency token and wins the race.
                    await store.Put(key, policy with { DeletingUntil = now + 3600 }, ct);
                    try { await db.SaveChangesAsync(ct); }
                    catch (DbUpdateConcurrencyException)
                    {
                        db.ChangeTracker.Clear();
                        continue;
                    }
                    var result = await executor.DeleteMediaAsync(Guid.Parse(key[6..]), ct);
                    if (!result.Success)
                    {
                        logger.LogWarning("Retention deferred for {Key}", key);
                        await store.Put(key, policy, ct);
                        await db.SaveChangesAsync(ct);
                    }
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "Archive retention failed");
            }
        }
    }
}
