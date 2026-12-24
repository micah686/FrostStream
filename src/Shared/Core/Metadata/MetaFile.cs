namespace Shared.Metadata;

/// <summary>Small metadata snapshot carried through the download saga.</summary>
public sealed record MetaFile
{
    public string? Title { get; init; }
    public ArchiveBranding? Branding { get; init; }
    public IReadOnlyList<string>? Creators { get; init; }
    public string OriginalUrl { get; init; } = "";
}

public sealed record ArchiveBranding(string? Title, string? Thumbnail);
