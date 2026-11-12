using Screenshots.Core.Abstractions;

namespace Screenshots.Core.Library;

/// <summary>One screenshot with the text read from it.</summary>
/// <param name="Text">Why <paramref name="Lines"/> is empty, or <see cref="TextState.Read"/> when it is not.</param>
/// <param name="Lines">The recognized lines in reading order, each with its box in pixels of the original image.</param>
public sealed record ScreenshotDetail(LibraryScreenshot Screenshot, TextState Text, IReadOnlyList<OcrLine> Lines);
