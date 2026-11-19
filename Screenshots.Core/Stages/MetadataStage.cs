using Screenshots.Core.Abstractions;
using Screenshots.Core.Pipeline;
using Screenshots.Core.Storage;
using SkiaSharp;

namespace Screenshots.Core.Stages;

/// <summary>Reads a screenshot's width and height in pixels and its file creation time, and stores them.</summary>
internal sealed class MetadataStage : IPipelineStage
{
    private readonly ImageRepository _images;

    public MetadataStage(ImageRepository images)
    {
        _images = images;
    }

    public string Name => "metadata";

    public int Version => 2;

    public bool IsAvailable => true;

    public async Task RunAsync(ImageRef image, CancellationToken cancellationToken)
    {
        var (width, height, ctimeUnixMs) = await LowPriorityWork.RunAsync(() => ReadMetadata(image.Path), cancellationToken);
        await _images.SaveDimensionsAsync(image.Id, width, height, cancellationToken);
        await _images.SaveCtimeAsync(image.Id, ctimeUnixMs, cancellationToken);
    }

    // Only the file header is read; the pixels are not decoded. The creation time is read while the file
    // is open: a missing file makes File.GetCreationTimeUtc return 1601-01-01 instead of throwing, and an
    // open file cannot be deleted, so the value always belongs to a file that exists.
    private static (int Width, int Height, long CtimeUnixMs) ReadMetadata(string path)
    {
        using var stream = File.OpenRead(path);
        using var codec = SKCodec.Create(stream)
            ?? throw new InvalidDataException("The file is not an image that can be read.");
        var created = new DateTimeOffset(File.GetCreationTimeUtc(path), TimeSpan.Zero);
        return (codec.Info.Width, codec.Info.Height, created.ToUnixTimeMilliseconds());
    }
}
