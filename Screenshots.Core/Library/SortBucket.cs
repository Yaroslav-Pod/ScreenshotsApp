using System.Globalization;

namespace Screenshots.Core.Library;

/// <summary>What kind of group a screenshot falls into under the current sort.</summary>
public enum SortBucketKind
{
    /// <summary>A month and year, or a first letter: <see cref="SortBucket.Text"/> holds the words to show.</summary>
    Text,

    /// <summary>Under 100 KB.</summary>
    SizeSmall,

    /// <summary>From 100 KB up to 1 MB.</summary>
    SizeMedium,

    /// <summary>From 1 MB up to 10 MB.</summary>
    SizeLarge,

    /// <summary>10 MB or more.</summary>
    SizeHuge,

    /// <summary>Wider than tall.</summary>
    Landscape,

    /// <summary>Taller than wide.</summary>
    Portrait,

    /// <summary>As wide as tall.</summary>
    Square,

    /// <summary>The picture's size is not read yet.</summary>
    UnknownShape,
}

/// <summary>
/// The group a screenshot belongs to under a sort: the label the gallery shows while scrolling. Months and letters
/// come as ready text; the other groups are named by <see cref="Kind"/> and the caller supplies the words,
/// because Core has no UI resources.
/// </summary>
public readonly record struct SortBucket(SortBucketKind Kind, string Text = "")
{
    private const long Kilobyte = 1024;
    private const long Megabyte = 1024 * Kilobyte;

    /// <summary>
    /// The group of <paramref name="screenshot"/> when the list is sorted by <paramref name="sort"/>.
    /// Dates are read in <paramref name="zone"/> and written in <paramref name="culture"/>.
    /// </summary>
    public static SortBucket For(LibraryScreenshot screenshot, GallerySort sort, CultureInfo culture, TimeZoneInfo zone) => sort switch
    {
        GallerySort.Modified => Month(screenshot.ModifiedAt, culture, zone),
        GallerySort.Created => Month(screenshot.CreatedAt, culture, zone),
        GallerySort.Name => FirstLetter(screenshot.Path, culture),
        GallerySort.Size => ForSize(screenshot.Size),
        GallerySort.AspectRatio => ForShape(screenshot.Width, screenshot.Height),
        _ => throw new ArgumentOutOfRangeException(nameof(sort), sort, null),
    };

    private static SortBucket Month(DateTimeOffset time, CultureInfo culture, TimeZoneInfo zone) =>
        new(SortBucketKind.Text, TimeZoneInfo.ConvertTime(time, zone).ToString("MMMM yyyy", culture));

    // A letter shows in upper case; digits, symbols and anything else share "#".
    private static SortBucket FirstLetter(string path, CultureInfo culture)
    {
        var name = System.IO.Path.GetFileName(path);
        var letter = name.Length > 0 && char.IsLetter(name[0])
            ? name[0].ToString().ToUpper(culture)
            : "#";
        return new SortBucket(SortBucketKind.Text, letter);
    }

    private static SortBucket ForSize(long bytes) => new(bytes switch
    {
        < 100 * Kilobyte => SortBucketKind.SizeSmall,
        < Megabyte => SortBucketKind.SizeMedium,
        < 10 * Megabyte => SortBucketKind.SizeLarge,
        _ => SortBucketKind.SizeHuge,
    });

    private static SortBucket ForShape(int? width, int? height) => new(
        (width, height) switch
        {
            (null, _) or (_, null) or (_, 0) => SortBucketKind.UnknownShape,
            var (w, h) when w > h => SortBucketKind.Landscape,
            var (w, h) when w < h => SortBucketKind.Portrait,
            _ => SortBucketKind.Square,
        });
}
