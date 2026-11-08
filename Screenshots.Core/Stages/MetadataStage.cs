using Screenshots.Core.Abstractions;
using Screenshots.Core.Pipeline;
using Screenshots.Core.Storage;
using SkiaSharp;

namespace Screenshots.Core.Stages;

/// <summary>Reads a screenshot's width and height in pixels and stores them.</summary>
internal sealed class MetadataStage : IPipelineStage
{
    private readonly ImageRepository _images;

    public MetadataStage(ImageRepository images)
    {
        _images = images;
    }

    public string Name => "metadata";

    public int Version => 1;

    public bool IsAvailable => true;

    public async Task RunAsync(ImageRef image, CancellationToken cancellationToken)
    {
        var (width, height) = await LowPriorityWork.RunAsync(() => ReadSize(image.Path), cancellationToken);
        await _images.SaveDimensionsAsync(image.Id, width, height, cancellationToken);
    }

    // Only the file header is read; the pixels are not decoded.
    private static (int Width, int Height) ReadSize(string path)
    {
        using var stream = File.OpenRead(path);
        using var codec = SKCodec.Create(stream)
            ?? throw new InvalidDataException("The file is not an image that can be read.");
        return (codec.Info.Width, codec.Info.Height);
    }
}
