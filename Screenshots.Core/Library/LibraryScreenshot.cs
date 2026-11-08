namespace Screenshots.Core.Library;

/// <summary>A screenshot the library knows about, as the UI lists it.</summary>
public sealed record LibraryScreenshot(long Id, string Path, long Size, DateTimeOffset ModifiedAt);
