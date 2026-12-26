using FluentStorage.Storage;
using FrostStream.ApplicationContracts;
using Microsoft.Extensions.Logging;
using Shared.Messaging;
using Shared.Storage;
using YtDlpSharpLib;
using YtDlpSharpLib.Downloads;
using YtDlpSharpLib.Options;

namespace Worker.Services;

internal sealed class ArchiveWorker(IMessageBus bus, IStoreProvider storage, IYtDlpClient client, PotOptionsApplier pot,
    ILogger<ArchiveWorker> logger) : SubscriptionBackgroundService
{
    protected override async Task RegisterSubscriptionsAsync(CancellationToken ct)
    {
        await SubscribeAsync<ArchivePreviewRequest>(bus, "archive.preview", async context =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(110));
            var source = context.Message.Source;
            var items = new List<ArchiveItem>();
            try
            {
                var options = new YtDlpOptions { VideoSelection = new() { PlaylistItems = "1:100" } };
                await foreach (var entry in client.GetPlaylistInfoAsync(source, ct: timeout.Token, overrideOptions: pot.Apply(options)))
                {
                    if (PlaylistCommandsConsumerService.ResolveEntryUrl(source, entry) is { } url)
                        items.Add(PlaylistCommandsConsumerService.Describe(url, entry));
                    if (items.Count >= 100) break;
                }
                await context.RespondAsync(new ArchiveResponse(Matches: items.ToArray()));
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Archive preview failed");
                await context.RespondAsync(new ArchiveResponse("Preview failed."));
            }
        }, "archive-workers", ct);

        await SubscribeAsync<SubtitleRequest>(bus, "archive.subtitles", async context =>
        {
            var request = context.Message;
            var success = false;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(110));
            var directory = Directory.CreateTempSubdirectory();
            try
            {
                await client.DownloadMetadataAsync(request.Url, directory.FullName, new MetadataDownloadOptions
                {
                    WriteSubtitles = true,
                    SubtitleLanguages = request.Language,
                    OutputTemplate = "track.%(ext)s",
                    YtDlp = pot.Apply(new()
                    {
                        Subtitle = new() { SubFormat = SubtitleFormat.Vtt },
                        VideoSelection = new() { NoPlaylist = true }
                    })!
                }, timeout.Token);
                var path = Path.Combine(directory.FullName, $"track.{request.Language}.vtt");
                if (File.Exists(path) && new FileInfo(path).Length > 0)
                {
                    var backend = await storage.GetAsync(request.StorageKey, timeout.Token);
                    await using var file = File.OpenRead(path);
                    await backend.SetObject(request.Path, file, append: false, timeout.Token);
                    success = true;
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Subtitle retrieval failed");
            }
            finally { directory.Delete(true); }
            await context.RespondAsync(new SubtitleResult(success));
        }, "subtitle-workers", ct);
    }
}
