using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Screenshots.Core.Library;

namespace Screenshots.App.ViewModels;

/// <summary>
/// The general facts of one screenshot as the info panels show them, already formatted for display: name, album, folder,
/// size, resolution and the two dates. Shared by the gallery's info panel and the Detail page, so both name the album
/// and format sizes and dates the same way.
/// </summary>
public sealed record ScreenshotFacts(
    string FileName,
    string AlbumName,
    string FolderPath,
    string SizeText,
    string ResolutionText,
    string CreatedText,
    string ModifiedText)
{
    /// <param name="screenshot">The screenshot to describe.</param>
    /// <param name="albums">The albums to name the screenshot's album from.</param>
    /// <param name="sizeFormats">The file size templates.</param>
    /// <param name="dimensionsFormat">The template for the resolution, with the width as {0} and the height as {1}.</param>
    public static ScreenshotFacts From(
        LibraryScreenshot screenshot,
        IReadOnlyList<AlbumOption> albums,
        FileSizeFormats sizeFormats,
        string dimensionsFormat) => new(
            Path.GetFileName(screenshot.Path),
            FindAlbumName(albums, screenshot.Path),
            Path.GetDirectoryName(screenshot.Path) ?? string.Empty,
            sizeFormats.Format(screenshot.Size),
            screenshot is { Width: { } width, Height: { } height }
                ? string.Format(CultureInfo.CurrentCulture, dimensionsFormat, width, height)
                : string.Empty,
            screenshot.CreatedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
            screenshot.ModifiedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));

    // The album is the watched folder that holds the file; with nested albums the deepest one wins.
    private static string FindAlbumName(IReadOnlyList<AlbumOption> albums, string path)
    {
        AlbumOption? best = null;
        var bestLength = -1;
        foreach (var option in albums)
        {
            if (option.Path is not { } albumPath)
            {
                continue;
            }

            var root = albumPath.TrimEnd('\\', '/');
            if (root.Length > bestLength
                && path.Length > root.Length
                && path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                && path[root.Length] is '\\' or '/')
            {
                best = option;
                bestLength = root.Length;
            }
        }

        return best?.Name ?? string.Empty;
    }
}
