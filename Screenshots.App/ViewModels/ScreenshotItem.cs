using System;
using System.Globalization;
using System.IO;
using Screenshots.Core.Library;

namespace Screenshots.App.ViewModels;

/// <summary>The text templates for file sizes, read from resources once on the UI thread.</summary>
public sealed record FileSizeFormats(string Bytes, string Kilobytes, string Megabytes);

/// <summary>One row of the screenshot list, with every value already formatted for display.</summary>
public sealed record ScreenshotItem(string FileName, string FolderPath, string SizeText, string ModifiedText)
{
    public static ScreenshotItem From(LibraryScreenshot screenshot, FileSizeFormats formats) => new(
        Path.GetFileName(screenshot.Path),
        Path.GetDirectoryName(screenshot.Path) ?? string.Empty,
        FormatSize(screenshot.Size, formats),
        screenshot.ModifiedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));

    private static string FormatSize(long bytes, FileSizeFormats formats) => bytes switch
    {
        < 1024 => string.Format(CultureInfo.CurrentCulture, formats.Bytes, bytes),
        < 1024 * 1024 => string.Format(CultureInfo.CurrentCulture, formats.Kilobytes, bytes / 1024.0),
        _ => string.Format(CultureInfo.CurrentCulture, formats.Megabytes, bytes / (1024.0 * 1024.0)),
    };
}
