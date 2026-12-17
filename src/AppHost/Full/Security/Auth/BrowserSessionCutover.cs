using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using Shared.Messaging;

namespace WebAPI.Auth;

/// <summary>Offline maintenance only. Stop every ticket writer before running this operation.</summary>
public static class BrowserSessionCutover
{
    public static async Task InvalidateAsync(INatsJSContext js, CancellationToken ct)
    {
        const string bucket = AuthSessionsTopology.BucketNameValue;
        const string streamName = "KV_" + bucket;
        const string filter = "$KV." + bucket + ".>";
        var stream = await js.GetStreamAsync(streamName, cancellationToken: ct);
        if (stream.Info.Config.Name != streamName || stream.Info.Config.Subjects?.SequenceEqual([filter]) != true)
            throw new InvalidOperationException("Unexpected session bucket topology. No tickets were purged.");

        // Leave the bucket definition, all other streams and the Data Protection ring intact.
        await stream.PurgeAsync(new StreamPurgeRequest { Filter = filter }, ct);
        await stream.RefreshAsync(ct);
        if (stream.Info.State.Messages != 0)
            throw new InvalidOperationException("Sessions remain. Stop all WebAPI writers and retry.");
    }
}
