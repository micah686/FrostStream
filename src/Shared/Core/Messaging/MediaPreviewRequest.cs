namespace Shared.Messaging;

public sealed record MediaPreviewRequest(MediaStreamLocationDto Source)
{
    public string PreviewPath => Source.StoragePath + $".v{Source.Version}.preview.mp4";
}
