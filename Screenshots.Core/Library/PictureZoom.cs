namespace Screenshots.Core.Library;

/// <summary>
/// The arithmetic of the Detail page's zoom, apart from any control. A ScrollView zooms by a factor of its content; at
/// factor 1 the picture is at its "fit" size, which never enlarges a picture: a small screenshot fits at its real pixels.
/// A fixed level is a percentage of the real pixels, so its factor depends on the fit size and on the screen scale.
/// Sizes are in DIPs (device independent pixels); <c>scale</c> is the screen scale (2 for 200 %), so one picture pixel is
/// <c>1 / scale</c> DIP.
/// </summary>
public static class PictureZoom
{
    /// <summary>The smallest zoom factor: fit.</summary>
    public const double MinFactor = 1;

    /// <summary>The largest zoom factor the page allows.</summary>
    public const double MaxFactor = 8;

    // How far from 1 a factor may be and still count as fit (ScrollView rounds its factor to a few decimals).
    private const double FitTolerance = 0.005;

    /// <summary>
    /// The width the picture is shown at when it fits: as large as the viewport holds, but not larger than its own pixels.
    /// Returns 0 while the picture's pixel size or the viewport is not known.
    /// </summary>
    public static double FitWidth(double viewportWidth, double viewportHeight, int pixelWidth, int pixelHeight, double scale)
    {
        if (pixelWidth <= 0 || pixelHeight <= 0 || viewportWidth <= 0 || viewportHeight <= 0 || scale <= 0)
        {
            return 0;
        }

        var realWidth = pixelWidth / scale;
        var widthThatFitsHeight = viewportHeight * pixelWidth / pixelHeight;
        return Math.Min(realWidth, Math.Min(viewportWidth, widthThatFitsHeight));
    }

    /// <summary>The zoom factor at which the picture is shown at <paramref name="percent"/> % of its real pixels. 0 without a fit.</summary>
    public static double FactorForPercent(int percent, double fitWidth, int pixelWidth, double scale) =>
        fitWidth <= 0 ? 0 : percent / 100.0 * pixelWidth / scale / fitWidth;

    /// <summary>The percentage of its real pixels the picture is shown at for this zoom factor, rounded. 0 without a fit.</summary>
    public static int PercentForFactor(double factor, double fitWidth, int pixelWidth, double scale) =>
        fitWidth <= 0 || pixelWidth <= 0
            ? 0
            : (int)Math.Round(factor * fitWidth * scale / pixelWidth * 100, MidpointRounding.AwayFromZero);

    /// <summary>True when a level's factor can be reached: not below fit and not above the largest zoom.</summary>
    public static bool IsAvailable(double factor) =>
        factor >= MinFactor - 1e-9 && factor <= MaxFactor + 1e-9;

    /// <summary>True when the zoom factor is fit (1, within the rounding of the control).</summary>
    public static bool IsFit(double factor) => Math.Abs(factor - 1) < FitTolerance;
}
