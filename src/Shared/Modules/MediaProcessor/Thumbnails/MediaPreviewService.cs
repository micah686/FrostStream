using System.Globalization;
using FrostStream.ApplicationContracts;
using MediaProcessor.Ffmpeg;
using MediaProcessor.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shared.Messaging;

namespace MediaProcessor.Thumbnails;

public sealed class MediaPreviewService(
    IDurableJobConsumer consumer,
    IMediaProcessorStorageClient storage,
    FfmpegRunner ffmpeg,
    IOptions<MediaProcessorOptions> options,
    ILogger<MediaPreviewService> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => consumer.ConsumePullAsync<MediaPreviewRequest>(
            StreamName.From(BackgroundJobsTopology.StreamNameValue),
            ConsumerName.From(BackgroundJobsTopology.MediaProcessorPreviewConsumer),
            context => GenerateAsync(context, stoppingToken),
            cancellationToken: stoppingToken);

    private async Task GenerateAsync(IDurableMessageContext<MediaPreviewRequest> context, CancellationToken cancellationToken)
    {
        var request = context.Message;
        var source = request.Source;
        var root = Path.Combine(options.Value.TempRoot, $"preview-{Guid.NewGuid():N}");
        await using var heartbeat = new JetStreamHeartbeat(context, logger);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(5));
        var token = deadline.Token;

        try
        {
            Directory.CreateDirectory(root);
            var input = Path.Combine(root, "source");
            var output = Path.Combine(root, "preview.mp4");
            await storage.DownloadToFileAsync(source.StorageKey, source.StoragePath, input, token);
            var probe = await ffmpeg.ProbeAsync(input, token);
            if (probe.HasVideo)
            {
                var duration = probe.DurationSeconds ?? 0;
                var seek = Math.Clamp(duration * 0.1, 0, Math.Max(0, duration - 6))
                    .ToString("0.###", CultureInfo.InvariantCulture);
                await ffmpeg.RunFfmpegAsync(
                    $"-hide_banner -y -ss {seek} -i {FfmpegRunner.Quote(input)} -map 0:V:0 -an -t 6 " +
                    "-vf \"fps=15,scale=320:320:force_original_aspect_ratio=decrease:force_divisible_by=2,setsar=1\" " +
                    $"-c:v libx264 -pix_fmt yuv420p -preset fast -crf 27 -movflags +faststart {FfmpegRunner.Quote(output)}",
                    root, token);
                if (new FileInfo(output).Length == 0)
                    throw new InvalidOperationException("ffmpeg did not produce a preview.");
                await storage.UploadFromFileAsync(output, source.StorageKey, request.PreviewPath, token);
            }

            await heartbeat.StopAsync();
            await context.AckAsync();
        }
        catch (FileNotFoundException)
        {
            await heartbeat.StopAsync();
            await context.AckAsync();
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not generate a preview for {MediaGuid}.", source.MediaGuid);
            await heartbeat.StopAsync();
            await context.NackAsync();
        }
        finally
        {
            FfmpegRunner.TryDeleteDirectory(root);
        }
    }
}
