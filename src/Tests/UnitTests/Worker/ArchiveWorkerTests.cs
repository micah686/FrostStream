using FluentStorage;
using FluentStorage.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shared.Messaging;
using Shared.Storage;
using Shouldly;
using TUnit.Core;
using UnitTests.Storage;
using Worker.Services;
using YtDlpSharpLib;
using YtDlpSharpLib.Downloads;

namespace UnitTests.Worker;

public sealed class ArchiveWorkerTests
{
    [Test]
    public async Task Subtitle_Request_Uses_Metadata_Only_And_Stores_Requested_Track()
    {
        var client = Substitute.For<IYtDlpClient>();
        client.DownloadMetadataAsync(Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<MetadataDownloadOptions>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var options = call.Arg<MetadataDownloadOptions>();
            options.WriteSubtitles.ShouldBeTrue();
            options.SubtitleLanguages.ShouldBe("en");
            return File.WriteAllTextAsync(Path.Combine(call.ArgAt<string>(1), "track.en.vtt"), "WEBVTT");
        });
        var provider = Substitute.For<IStoreProvider>();
        var storage = StorageFactory.InMemory();
        provider.GetAsync("local", Arg.Any<CancellationToken>()).Returns(storage);
        var bus = new FakeMessageBus();
        var pot = new PotOptionsApplier(Options.Create(new PotProviderOptions()), new PotShimEndpoint());
        using var worker = new ArchiveWorker(bus, provider, client, pot, NullLogger<ArchiveWorker>.Instance);
        await worker.StartAsync(default);
        await worker.RegistrationCompleted.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            var response = await bus.InvokeAsync<SubtitleRequest, SubtitleResult>("archive.subtitles",
                new("https://example.org/media", "local", "caption.vtt", "en"));
            response.ShouldNotBeNull().Success.ShouldBeTrue();
            (await storage.ObjectExists("caption.vtt")).ShouldBeTrue();
            client.ReceivedCalls().Single().GetMethodInfo().Name.ShouldBe(nameof(IYtDlpClient.DownloadMetadataAsync));
        }
        finally { await worker.StopAsync(default); }
    }
}
