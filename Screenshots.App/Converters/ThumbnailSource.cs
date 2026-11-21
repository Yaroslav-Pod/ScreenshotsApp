using System;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Screenshots.Core.Library;

namespace Screenshots.App.Converters;

/// <summary>
/// Turns a thumbnail file path into an image for a tile. It runs when the grid realizes the
/// tile, on the UI thread, so only tiles near the viewport load a picture.
/// </summary>
public static class ThumbnailSource
{
    // The detail page shows the thumbnail as a placeholder at 640 px wide; a
    // bigger decode would only cost memory there.
    private const int DecodeWidth = 640;

    /// <summary>
    /// Pixel height of a gallery tile on screen, rounded up to a step of 128 (the page keeps it current). The tile's
    /// picture is decoded to fit that height and no larger, so the decoded bitmap is no bigger than the tile needs.
    /// </summary>
    public static int BoxHeight { get; set; } = 640;

    /// <summary>
    /// The picture of a gallery tile: the file and decode width come from <see cref="TilePicture.Plan"/>, so a small
    /// screenshot shows from its own file and a big one from its thumbnail, or from the file when the tile is larger
    /// than the thumbnail. A changed revision makes x:Bind call this again, which also picks up a new <see cref="BoxHeight"/>.
    /// </summary>
    /// <param name="thumbnailPath">The thumbnail file, or null while it is not made yet.</param>
    /// <param name="originalPath">The screenshot file.</param>
    /// <param name="width">Pixel width of the screenshot, or 0 while unknown.</param>
    /// <param name="height">Pixel height of the screenshot, or 0 while unknown.</param>
    /// <param name="tileRatio">Width divided by height of the tile (the layout's ratio, not the picture's).</param>
    /// <param name="revision">Not used for the picture; a changed number makes x:Bind call this again.</param>
    public static ImageSource? Load(string? thumbnailPath, string originalPath, int width, int height, double tileRatio, int revision)
    {
        var plan = TilePicture.Plan(width > 0 ? width : null, height > 0 ? height : null, thumbnailPath is not null, tileRatio, BoxHeight);
        var path = plan.File switch
        {
            PictureFile.Thumbnail => thumbnailPath,
            PictureFile.Original => originalPath,
            _ => null,
        };

        if (path is null)
        {
            return null;
        }

        var image = new BitmapImage(new Uri(path))
        {
            // A rescanned file is written to the same path; without this the old picture is reused.
            CreateOptions = BitmapCreateOptions.IgnoreImageCache,
        };

        // Only the width is set: the decoder keeps the proportions, so the height follows.
        if (plan.DecodeWidth > 0)
        {
            image.DecodePixelWidth = plan.DecodeWidth;
        }

        return image;
    }

    /// <summary>
    /// A filmstrip tile's picture: the thumbnail decoded at 256 px wide, enough for a 96 DIP tile at 200 % scale, so a
    /// strip of many tiles stays light. Null while the thumbnail is not made yet (the tile shows its grey background).
    /// </summary>
    /// <param name="path">The thumbnail file, or null while it is not made yet.</param>
    /// <param name="revision">Not used for the picture; a changed number makes x:Bind call this again.</param>
    public static ImageSource? Small(string? path, int revision)
    {
        if (path is null)
        {
            return null;
        }

        return new BitmapImage(new Uri(path))
        {
            DecodePixelWidth = 256,
            CreateOptions = BitmapCreateOptions.IgnoreImageCache,
        };
    }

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
