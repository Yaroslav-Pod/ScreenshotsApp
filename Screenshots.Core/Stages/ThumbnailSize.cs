namespace Screenshots.Core.Stages;

/// <summary>
/// How large a thumbnail is. The limit is on the number of pixels, not on the long side: a justified row sizes a tile
/// by its height, so a wide picture's tile is much wider than a square one's, and a thumbnail that was fitted into a
/// box by its long side leaves a wide banner with only a few rows of pixels.
/// </summary>
public static class ThumbnailSize
{
    /// <summary>Most pixels a thumbnail has (about 1280 x 800).</summary>
    public const int MaxPixels = 1_024_000;

    /// <summary>Longest side a thumbnail may have, so an extreme banner does not become a huge file.</summary>
    public const int MaxSide = 4096;

    /// <summary>The thumbnail's size for a picture of this size. A picture within the limits keeps its size: it is never enlarged.</summary>
    public static (int Width, int Height) For(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return (Math.Max(1, width), Math.Max(1, height));
        }

        var scale = Math.Min(
            1.0,
            Math.Min(Math.Sqrt(MaxPixels / ((double)width * height)), MaxSide / (double)Math.Max(width, height)));

        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    /// <summary>True when the thumbnail would be as large as the picture itself, so the file is just as good to show.</summary>
    public static bool KeepsOriginalSize(int width, int height) => For(width, height) == (width, height);
}
