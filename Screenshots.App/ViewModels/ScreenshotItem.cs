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
    private ScreenshotItem(long id, string fileName, string folderPath, string sizeText, string modifiedText, string? thumbnailPath)
    {
        Id = id;
        FileName = fileName;
        FolderPath = folderPath;
        SizeText = sizeText;
        ModifiedText = modifiedText;
        ThumbnailPath = thumbnailPath;
    }

    public long Id { get; }

    public string FileName { get; }

    public string FolderPath { get; }

    public string SizeText { get; }

    public string ModifiedText { get; }

    /// <summary>Full file name, size and date on separate lines, shown as the tile's tooltip.</summary>
    public string Details => $"{FileName}\n{SizeText}\n{ModifiedText}";

    /// <summary>Full path of the thumbnail file, or null until it exists.</summary>
    [ObservableProperty]
    public partial string? ThumbnailPath { get; private set; }

    /// <summary>
    /// Raised by one each time a thumbnail is stored. A rescanned file keeps its thumbnail path,
    /// so the number is what tells the row to load the new picture.
    /// </summary>
    [ObservableProperty]
    public partial int ThumbnailRevision { get; private set; }

    public static ScreenshotItem From(LibraryScreenshot screenshot, FileSizeFormats formats) => new(
        screenshot.Id,
        Path.GetFileName(screenshot.Path),
        Path.GetDirectoryName(screenshot.Path) ?? string.Empty,
        formats.Format(screenshot.Size),
        screenshot.ModifiedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
        screenshot.ThumbnailPath);

    /// <summary>Shows the thumbnail the stage just stored. Call on the UI thread.</summary>
    public void SetThumbnail(string? path)
    {
        ThumbnailPath = path;
        ThumbnailRevision++;
    }
}
