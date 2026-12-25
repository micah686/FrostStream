using System.Text.Json.Serialization;

namespace YtDlpSharpLib.Models;

/// <summary>Metadata describing a single chapter or section of a video.</summary>
public sealed record ChapterInfo
{
    /// <summary>Chapter title.</summary>
    public string? Title { get; init; }

    /// <summary>Start time in seconds.</summary>
    [JsonPropertyName("start_time")]
    public double? StartTime { get; init; }

    /// <summary>SponsorBlock category ID, when this chapter is a community segment.</summary>
    public string? Category { get; init; }

    /// <summary>SponsorBlock action type, such as skip, poi, or chapter.</summary>
    public string? Type { get; init; }

    /// <summary>End time in seconds.</summary>
    [JsonPropertyName("end_time")]
    public double? EndTime { get; init; }
}
