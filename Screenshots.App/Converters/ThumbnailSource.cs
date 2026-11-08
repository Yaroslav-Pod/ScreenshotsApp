using System;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Screenshots.App.Converters;

/// <summary>
/// Turns a thumbnail file path into an image for a list row. It runs when the list realizes the
/// row, on the UI thread, so only rows on screen load a picture.
/// </summary>
public static class ThumbnailSource
{
    // Rows show the picture at 64 px wide; twice that stays sharp on high-DPI screens
    // and keeps the decoded bitmap small.
    private const int DecodeWidth = 128;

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
