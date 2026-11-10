using System;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Screenshots.App.Converters;

/// <summary>
/// Turns a thumbnail file path into an image for a tile. It runs when the grid realizes the
/// tile, on the UI thread, so only tiles near the viewport load a picture.
/// </summary>
public static class ThumbnailSource
{
    // Tiles show the picture 192 px wide; 640 is the stored thumbnail's long side, so a
    // high-DPI screen stays sharp and the decoded bitmap is never larger than the file.
    private const int DecodeWidth = 640;

    /// <param name="path">The thumbnail file, or null while it is not made yet.</param>
    /// <param name="revision">Not used for the picture; a changed number makes x:Bind call this again.</param>
    public static ImageSource? FromPath(string? path, int revision)
    {
        if (path is null)
        {
            return null;
        }

        return new BitmapImage(new Uri(path))
        {
            DecodePixelWidth = DecodeWidth,

            // A rescanned file is written to the same path; without this the old picture is reused.
            CreateOptions = BitmapCreateOptions.IgnoreImageCache,
        };
    }
}
