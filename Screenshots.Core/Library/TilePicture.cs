using Screenshots.Core.Stages;

namespace Screenshots.Core.Library;

/// <summary>Which file a tile draws its picture from.</summary>
public enum PictureFile
{
    /// <summary>Nothing to draw yet.</summary>
    None,

    /// <summary>The thumbnail file.</summary>
    Thumbnail,

    /// <summary>The screenshot file itself.</summary>
    Original,
}

/// <summary>The file a tile should load and the width to decode it at.</summary>
/// <param name="File">The file to draw from.</param>
/// <param name="DecodeWidth">Pixel width to decode to (the height follows the proportions), or 0 to decode the file whole.</param>
public readonly record struct TilePicturePlan(PictureFile File, int DecodeWidth);

/// <summary>Decides how a gallery tile gets its picture sharp without decoding more than the tile can show.</summary>
public static class TilePicture
{
    /// <summary>
    /// The picture is drawn to fit a box <c>boxHeight</c> high and <c>boxHeight * tileRatio</c> wide.
    /// A screenshot the thumbnail rule leaves at its size is shown from the file itself (no JPEG loss).
    /// A bigger one is shown from its thumbnail while that has at least the pixels the box needs; when the tile is
    /// larger than the thumbnail (big tiles, a sharp screen), from the file, decoded at the size the box needs.
    /// </summary>
    /// <param name="width">Picture width in pixels, or null while unknown.</param>
    /// <param name="height">Picture height in pixels, or null while unknown.</param>
    /// <param name="hasThumbnail">True when the thumbnail file exists.</param>
    /// <param name="tileRatio">Width divided by height of the tile.</param>
    /// <param name="boxHeight">Pixel height of the tile on screen.</param>
    public static TilePicturePlan Plan(int? width, int? height, bool hasThumbnail, double tileRatio, int boxHeight)
    {
        if (width is not > 0 || height is not > 0)
        {
            return new TilePicturePlan(hasThumbnail ? PictureFile.Thumbnail : PictureFile.None, 0);
        }

        int w = width.Value, h = height.Value;
        var boxWidth = Math.Max(1, (int)Math.Ceiling(boxHeight * tileRatio));
        var fit = Math.Min(1.0, Math.Min(boxWidth / (double)w, Math.Max(1, boxHeight) / (double)h));
        var needWidth = Math.Max(1, (int)Math.Round(w * fit));
        var needHeight = Math.Max(1, (int)Math.Round(h * fit));

        var (thumbWidth, thumbHeight) = ThumbnailSize.For(w, h);
        PictureFile file;
        int fileWidth;
        if (ThumbnailSize.KeepsOriginalSize(w, h))
        {
            file = PictureFile.Original;
            fileWidth = w;
        }
        else if (hasThumbnail && thumbWidth >= needWidth && thumbHeight >= needHeight)
        {
            file = PictureFile.Thumbnail;
            fileWidth = thumbWidth;
        }
        else
        {
            file = PictureFile.Original;
            fileWidth = w;
        }

        return new TilePicturePlan(file, needWidth < fileWidth ? needWidth : 0);
    }
}
