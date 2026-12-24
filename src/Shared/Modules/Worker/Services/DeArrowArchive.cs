using System.Globalization;
using System.Text.Json;

using Shared.Metadata;

namespace Worker.Services;

internal static class DeArrowArchive
{
    private const int MaxImageBytes = 180 * 1024;
    private const int MaxBrandingBytes = 128 * 1024;
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    public static async Task<ArchiveBranding?> ImportAsync(string? id, CancellationToken ct)
    {
        if (id is not { Length: 11 } || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
            return null;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            using var brandingResponse = await Client.GetAsync(
                $"https://sponsor.ajay.app/api/branding?videoID={id}", HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var branding = await ReadLimitedAsync(brandingResponse, MaxBrandingBytes, timeout.Token);
            if (branding is null)
                return null;

            using var document = JsonDocument.Parse(branding);
            var bestTitle = FirstTrusted(document.RootElement, "titles");
            var title = bestTitle is { } titleEntry && titleEntry.TryGetProperty("title", out var titleValue)
                && titleValue.ValueKind == JsonValueKind.String ? titleValue.GetString()?.Trim() : null;
            if (title is { Length: > 350 }) title = title[..350];

            var thumbnail = FirstTrusted(document.RootElement, "thumbnails");
            var image = await GetThumbnailAsync(id, thumbnail, timeout.Token);
            return !string.IsNullOrWhiteSpace(title) || image is not null ? new ArchiveBranding(title, image) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException)
        {
            return null;
        }
    }

    private static JsonElement? FirstTrusted(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var list)
            || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            return null;
        var first = list[0];
        if (first.ValueKind != JsonValueKind.Object || first.TryGetProperty("original", out var original)
            && original.ValueKind == JsonValueKind.True)
            return null;
        return first.TryGetProperty("locked", out var locked) && locked.ValueKind == JsonValueKind.True
            || first.TryGetProperty("votes", out var votes) && votes.ValueKind == JsonValueKind.Number
            && votes.TryGetInt32(out var count) && count >= 0 ? first : null;
    }

    private static async Task<string?> GetThumbnailAsync(string id, JsonElement? thumbnail, CancellationToken ct)
    {
        if (thumbnail is not { } entry || !entry.TryGetProperty("timestamp", out var stamp)
            || stamp.ValueKind != JsonValueKind.Number || !stamp.TryGetDouble(out var time) || !double.IsFinite(time) || time < 0)
            return null;

        try
        {
            var timestamp = time.ToString(CultureInfo.InvariantCulture);
            using var response = await Client.GetAsync(
                $"https://dearrow-thumb.ajay.app/api/v1/getThumbnail?videoID={id}&time={timestamp}",
                HttpCompletionOption.ResponseHeadersRead, ct);
            var bytes = await ReadLimitedAsync(response, MaxImageBytes, ct);
            if (bytes is null) return null;
            var mime = response.Content.Headers.ContentType?.MediaType;
            return mime switch
            {
                "image/jpeg" when bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xd8, 0xff })
                    => $"data:image/jpeg;base64,{Convert.ToBase64String(bytes)}",
                "image/png" when bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
                    => $"data:image/png;base64,{Convert.ToBase64String(bytes)}",
                "image/webp" when bytes.Length >= 12 && bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8)
                    && bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8)
                    => $"data:image/webp;base64,{Convert.ToBase64String(bytes)}",
                _ => null
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            return null;
        }
    }

    private static async Task<byte[]?> ReadLimitedAsync(HttpResponseMessage response, int limit, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > limit)
            return null;
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > limit) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.Length == 0 ? null : buffer.ToArray();
    }
}

