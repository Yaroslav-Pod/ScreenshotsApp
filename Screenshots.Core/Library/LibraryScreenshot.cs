namespace Screenshots.Core.Library;

/// <summary>
/// A screenshot the library knows about, as the UI lists it. <c>Width</c>, <c>Height</c> and
/// <c>ThumbnailPath</c> are null until the background stages have processed it.
/// </summary>
public sealed record LibraryScreenshot(
    long Id,
    string Path,
    long Size,
    DateTimeOffset ModifiedAt,
    int? Width = null,
    int? Height = null,
    string? ThumbnailPath = null);
