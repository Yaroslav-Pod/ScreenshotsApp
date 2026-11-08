using Screenshots.Core.Abstractions;
using Screenshots.Core.Pipeline;
using Screenshots.Core.Storage;
using SkiaSharp;

namespace Screenshots.Core.Stages;

/// <summary>
/// Makes a small JPEG copy of a screenshot, <c>&lt;ThumbnailsFolder&gt;/&lt;id&gt;.jpg</c>, and stores its path.
/// The thumbnail is a cache: it can be deleted and made again from the original file.
/// </summary>
internal sealed class ThumbnailStage : IPipelineStage
{
    /// <summary>Length in pixels of the longer side of a thumbnail. Smaller images are not enlarged.</summary>
    public const int MaxSide = 320;

    private const int JpegQuality = 80;

    private readonly ImageRepository _images;
    private readonly IAppPaths _paths;

    public ThumbnailStage(ImageRepository images, IAppPaths paths)
    {
        _images = images;
        _paths = paths;
    }

    public string Name => "thumbnail";

    public int Version => 1;

    public bool IsAvailable => true;

    public async Task RunAsync(ImageRef image, CancellationToken cancellationToken)
    {
        var thumbnailPath = Path.Combine(_paths.ThumbnailsFolder, $"{image.Id}.jpg");
        await LowPriorityWork.RunAsync(() => MakeThumbnail(image.Path, thumbnailPath), cancellationToken);
        await _images.SaveThumbnailPathAsync(image.Id, thumbnailPath, cancellationToken);
    }

    private static string MakeThumbnail(string sourcePath, string thumbnailPath)
    {
        using var stream = File.OpenRead(sourcePath);
        using var codec = SKCodec.Create(stream)
            ?? throw new InvalidDataException("The file is not an image that can be read.");

        var full = codec.Info;
        var scale = Math.Min(1f, MaxSide / (float)Math.Max(full.Width, full.Height));
        var target = new SKImageInfo(
            Math.Max(1, (int)Math.Round(full.Width * scale)),
            Math.Max(1, (int)Math.Round(full.Height * scale)));

        // Some formats (JPEG) can decode straight to a fraction of their size, which saves most of
        // the memory and time for a large screenshot. Others (PNG) return the full size here.
        var decodeSize = codec.GetScaledDimensions(scale);
        using var decoded = SKBitmap.Decode(codec, new SKImageInfo(decodeSize.Width, decodeSize.Height))
            ?? throw new InvalidDataException("The image could not be decoded.");

        using var scaled = decoded.Width == target.Width && decoded.Height == target.Height
            ? null
            : decoded.Resize(target, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
                ?? throw new InvalidDataException("The image could not be resized.");

        using var image = SKImage.FromBitmap(scaled ?? decoded);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality)
            ?? throw new InvalidDataException("The thumbnail could not be encoded.");

        // Written beside the final name and then renamed, so the UI never reads a half-written file.
        Directory.CreateDirectory(Path.GetDirectoryName(thumbnailPath)!);
        var partialPath = thumbnailPath + ".partial";
        try
        {
            using (var output = File.Create(partialPath))
            {
                jpeg.SaveTo(output);
            }

            File.Move(partialPath, thumbnailPath, overwrite: true);
        }
        finally
        {
            File.Delete(partialPath);
        }

        return thumbnailPath;
    }
}
