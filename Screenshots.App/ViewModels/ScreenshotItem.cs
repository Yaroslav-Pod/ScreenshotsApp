using System;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using Screenshots.Core.Library;

namespace Screenshots.App.ViewModels;

/// <summary>The text templates for file sizes, read from resources once on the UI thread.</summary>
public sealed record FileSizeFormats(string Bytes, string Kilobytes, string Megabytes)
{
    /// <summary>A file size as "512 B", "1.5 KB" or "3.2 MB" in the current culture.</summary>
    public string Format(long bytes) => bytes switch
    {
        < 1024 => string.Format(CultureInfo.CurrentCulture, Bytes, bytes),
        < 1024 * 1024 => string.Format(CultureInfo.CurrentCulture, Kilobytes, bytes / 1024.0),
        _ => string.Format(CultureInfo.CurrentCulture, Megabytes, bytes / (1024.0 * 1024.0)),
    };
}

/// <summary>
/// One row of the screenshot list, with every value already formatted for display. Only the
/// thumbnail changes after creation: it arrives when the background stage has made it.
/// </summary>
public sealed partial class ScreenshotItem : ObservableObject
{
    /// <summary>Used by the layout for a screenshot whose picture size is not read yet.</summary>
    public const double UnknownAspectRatio = 4.0 / 3.0;


    private ScreenshotItem(LibraryScreenshot source, string fileName, string folderPath, string sizeText, string modifiedText, string? thumbnailPath)
    {
        Source = source;
        Id = source.Id;
        FileName = fileName;
        FolderPath = folderPath;
        SizeText = sizeText;
        ModifiedText = modifiedText;
        ThumbnailPath = thumbnailPath;
    }

    public long Id { get; }

    /// <summary>The Core record this tile shows; its picture size is replaced when the metadata stage finishes.</summary>
    public LibraryScreenshot Source { get; private set; }

    /// <summary>Width divided by height of the picture, or <see cref="UnknownAspectRatio"/> until the size is read.</summary>
    public double AspectRatio => Source is { Width: > 0, Height: > 0 }
        ? (double)Source.Width.Value / Source.Height.Value
        : UnknownAspectRatio;

    /// <summary>The screenshot file, which a small screenshot's tile draws from directly.</summary>
    public string OriginalPath => Source.Path;

    /// <summary>Pixel width of the picture, or 0 while unknown.</summary>
    public int PixelWidth => Source.Width ?? 0;

    /// <summary>Pixel height of the picture, or 0 while unknown.</summary>
    public int PixelHeight => Source.Height ?? 0;

    public string FileName { get; }

    /// <summary>The file format as the tile's badge: "PNG", "JPG" (also for .jpeg), "WEBP", "BMP".</summary>
    public string FormatBadge { get; private init; } = string.Empty;

    public string FolderPath { get; }

    public string SizeText { get; }

    public string ModifiedText { get; }

    /// <summary>Full file name, size and date on separate lines, shown as the tile's tooltip.</summary>
    public string Details => $"{FileName}\n{SizeText}\n{ModifiedText}";

    /// <summary>
    /// Full path of the thumbnail file, or null until it exists. Not observable by itself: it only changes together
    /// with <see cref="ThumbnailRevision"/>, which is what tells the tile to load its picture again.
    /// </summary>
    public string? ThumbnailPath { get; private set; }

    /// <summary>
    /// Raised by one each time the picture may have changed (a thumbnail was stored, the size became known, the tile
    /// size passed a decode step). A rescanned file keeps its thumbnail path, so the number is what tells the tile.
    /// </summary>
    [ObservableProperty]
    public partial int ThumbnailRevision { get; private set; }

    /// <summary>The name of the group of a search result ("All words", "2 of 3 words"); empty when the tile is not a search result.</summary>
    public string MatchLabel { get; private init; } = string.Empty;

    /// <summary>The percent of a search result, "87%", for the tile's badge and the info panel; empty when the tile is not a search result.</summary>
    public string MatchPercentText { get; private init; } = string.Empty;

    /// <summary>True for a search result: the tile shows its badge.</summary>
    public bool HasMatch => MatchPercentText.Length > 0;

    /// <param name="matchLabel">The group name of a search result; omitted for a tile of the normal list.</param>
    /// <param name="matchPercentText">The percent of a search result; omitted for a tile of the normal list.</param>
    public static ScreenshotItem From(LibraryScreenshot screenshot, FileSizeFormats formats, string matchLabel = "", string matchPercentText = "") => new(
        screenshot,
        Path.GetFileName(screenshot.Path),
        Path.GetDirectoryName(screenshot.Path) ?? string.Empty,
        formats.Format(screenshot.Size),
        screenshot.ModifiedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
        screenshot.ThumbnailPath)
    {
        FormatBadge = BadgeFor(Path.GetExtension(screenshot.Path)),
        MatchLabel = matchLabel,
        MatchPercentText = matchPercentText,
    };

    private static string BadgeFor(string extension) =>
        extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
            ? "JPG"
            : extension.TrimStart('.').ToUpperInvariant();

    /// <summary>Makes the tile load its picture again, for example after the tile size passed a decode step. Call on the UI thread.</summary>
    public void RefreshPicture() => ThumbnailRevision++;

    /// <summary>
    /// Takes the thumbnail path and the picture size the background stages stored, and makes the tile load its picture
    /// once. Returns true when the tile's aspect ratio changed, so its row has to be laid out again. Call on the UI thread.
    /// </summary>
    public bool Update(string? thumbnailPath, int? width, int? height)
    {
        var before = AspectRatio;
        Source = Source with { Width = width, Height = height };
        ThumbnailPath = thumbnailPath;
        ThumbnailRevision++;
        return AspectRatio != before;
    }
}
