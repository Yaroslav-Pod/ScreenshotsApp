using System;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Screenshots.App.Converters;

/// <summary>
/// Turns a screenshot file path into the picture of the Detail page. The file is decoded by the
/// image pipeline off the UI thread, and never wider than <see cref="MaxDecodeWidth"/> pixels, so a
/// 4K screenshot costs about as much memory as a 2560 px one.
/// </summary>
public static class FullImageSource
{
    // Wider than any window the page is shown in at 100 % scale; larger images are decoded smaller.
    private const int MaxDecodeWidth = 2560;

    /// <param name="path">The screenshot file, or null when it is missing.</param>
    /// <param name="width">The image width in pixels from the metadata, or 0 when it is not known yet.</param>
    public static ImageSource? FromPath(string? path, int width)
    {
        if (path is null)
        {
            return null;
        }

        // DecodePixelWidth is set before the source, so the file is decoded once at the final size.
        var bitmap = new BitmapImage
        {
            CreateOptions = BitmapCreateOptions.IgnoreImageCache,
        };
        if (width > 0)
        {
            bitmap.DecodePixelWidth = Math.Min(width, MaxDecodeWidth);
        }

        bitmap.UriSource = new Uri(path);
        return bitmap;
    }
}
