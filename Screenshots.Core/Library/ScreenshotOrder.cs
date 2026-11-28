namespace Screenshots.Core.Library;

/// <summary>
/// The gallery's sort orders for screenshots already in memory (the search results). The gallery list itself is sorted by the
/// database (<c>ImageRepository.GetScreenshotsAsync</c>); both follow the same rules, and a test keeps them from drifting apart:
/// the value of the sort in the chosen direction, then the id in the same direction; a name ignores case and the folder; a
/// screenshot whose picture size is not read comes last in the aspect ratio sort in either direction.
/// </summary>
internal static class ScreenshotOrder
{
    public static IComparer<LibraryScreenshot> For(GallerySort sort, SortDirection direction) =>
        Comparer<LibraryScreenshot>.Create((a, b) => Compare(a, b, sort, direction));

    private static int Compare(LibraryScreenshot a, LibraryScreenshot b, GallerySort sort, SortDirection direction)
    {
        var sign = direction == SortDirection.Ascending ? 1 : -1;
        var byValue = sort switch
        {
            GallerySort.Created => a.CreatedAt.CompareTo(b.CreatedAt) * sign,
            GallerySort.Size => a.Size.CompareTo(b.Size) * sign,
            GallerySort.Name => string.Compare(Path.GetFileName(a.Path), Path.GetFileName(b.Path), StringComparison.CurrentCultureIgnoreCase) * sign,
            GallerySort.AspectRatio => CompareShape(a, b, sign),
            _ => a.ModifiedAt.CompareTo(b.ModifiedAt) * sign,
        };

        return byValue != 0 ? byValue : a.Id.CompareTo(b.Id) * sign;
    }

    private static int CompareShape(LibraryScreenshot a, LibraryScreenshot b, int sign)
    {
        var aKnown = IsKnown(a);
        var bKnown = IsKnown(b);
        if (aKnown != bKnown)
        {
            // Unknown sizes last, whichever way the known ones are ordered.
            return aKnown ? -1 : 1;
        }

        return aKnown ? Ratio(a).CompareTo(Ratio(b)) * sign : 0;
    }

    private static bool IsKnown(LibraryScreenshot s) => s.Width is not null && s.Height is > 0;

    private static double Ratio(LibraryScreenshot s) => (double)s.Width!.Value / s.Height!.Value;
}
