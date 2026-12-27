using System.Reflection;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using WebAPI.Auth;

namespace WebAPI;

public sealed record LogLine(DateTimeOffset Time, string Level, string Category, string Message);

public sealed class ApplicationLog : ILoggerProvider
{
    private readonly Queue<LogLine> lines = new();
    public ILogger CreateLogger(string categoryName) => new Sink(categoryName, lines);
    public void Dispose() { }
    public LogLine[] Snapshot()
    {
        lock (lines) return lines.Reverse().ToArray();
    }

    private sealed class Sink(string category, Queue<LogLine> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information && level < LogLevel.None;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(level)) return;
            // Keep templates only. Arguments and exception messages may contain credentials.
            var template = (state as IEnumerable<KeyValuePair<string, object?>>)?
                .FirstOrDefault(pair => pair.Key == "{OriginalFormat}").Value as string;
            var message = template ?? id.Name ?? $"Event {id.Id}";
            if (error != null) message += $" ({error.GetType().Name})";
            lock (lines)
            {
                if (lines.Count >= 300) lines.Dequeue();
                lines.Enqueue(new(DateTimeOffset.UtcNow, level.ToString(), category,
                    message.Length > 1000 ? message[..1000] : message));
            }
        }
    }
}

[ApiController]
[Route("api/admin/system")]
public sealed class DiagnosticsController(ApplicationLog log, HealthCheckService health, IHttpClientFactory clients)
    : ControllerBase
{
    [HttpGet("diagnostics")]
    [Endpoint(EndpointIds.Diagnostics)]
    [EndpointSummary("Read system diagnostics")]
    [EndpointDescription("Returns service health and recent application log templates for callers with the system management permission.")]
    public async Task<IActionResult> Diagnostics(CancellationToken ct)
    {
        var report = await health.CheckHealthAsync(ct);
        return Ok(new
        {
            status = report.Status.ToString(),
            checks = report.Entries.Select(e => new { name = e.Key, status = e.Value.Status.ToString() }),
            logs = log.Snapshot()
        });
    }

    public sealed record Release([property: JsonPropertyName("tag_name")] string Tag,
        string? Body, bool Draft, bool Prerelease);

    [HttpGet("releases")]
    [Endpoint(EndpointIds.ApplicationReleases)]
    [EndpointSummary("Check for FrostStream releases")]
    [EndpointDescription("Returns stable releases and installed version information for callers with the system management permission.")]
    public async Task<IActionResult> Releases(CancellationToken ct)
    {
        var installed = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+')[0];
        try
        {
            var releases = await clients.CreateClient("releases").GetFromJsonAsync<Release[]>(
                "https://api.github.com/repos/micah686/FrostStream/releases?per_page=100", ct);
            var current = ParseVersion(installed);
            var stable = (releases ?? []).Where(r => !r.Draft && !r.Prerelease && ParseVersion(r.Tag) != null)
                .OrderByDescending(r => ParseVersion(r.Tag))
                .Select(r => new { tag = r.Tag, notes = r.Body, newer = current != null && ParseVersion(r.Tag) > current });
            return Ok(new { installed, comparable = current != null, releases = stable });
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
        {
            return StatusCode(502, "Unable to check GitHub releases.");
        }
    }

    public static Version? ParseVersion(string? tag) =>
        Version.TryParse(tag?.TrimStart('v', 'V'), out var v)
            ? new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision)) : null;
}
