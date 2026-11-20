namespace Screenshots.Core.Library;

/// <summary>
/// A screenshot the library knows about, as the UI lists it. <c>CreatedAt</c> is the file's creation time, or
/// the modified time until the metadata stage has read it. <c>Width</c>, <c>Height</c> and
/// <c>ThumbnailPath</c> are null until the background stages have processed it.
/// </summary>
public sealed record LibraryScreenshot(
    long Id,
    string Path,
    long Size,
    DateTimeOffset ModifiedAt,
    DateTimeOffset CreatedAt,
    int? Width = null,
    int? Height = null,
    string? ThumbnailPath = null);
