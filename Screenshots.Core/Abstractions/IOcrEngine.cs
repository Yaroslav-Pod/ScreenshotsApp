namespace Screenshots.Core.Abstractions;

/// <summary>
/// Reads the text lines of an image. Implemented outside Core (<c>Screenshots.Ocr.Onnx</c>) so that Core
/// depends on no OCR package, and so that tests can use a fake engine.
/// </summary>
public interface IOcrEngine
{
    /// <summary>Stable id stored with every result, e.g. "paddle-v5-eslav".</summary>
    string Name { get; }

    /// <summary>Bump when the model or the post-processing changes; screenshots read by an older version are read again.</summary>
    int Version { get; }

    /// <summary>False when a model file is missing or cannot be loaded. The OCR stage is then unavailable and the app keeps working.</summary>
    bool IsAvailable { get; }

    /// <summary>Reads one image file. Throws when the file cannot be read as an image or the engine fails.</summary>
    Task<OcrResult> RecognizeAsync(string imagePath, CancellationToken cancellationToken);
}

/// <summary>The lines of one image in reading order: top to bottom, then left to right.</summary>
public sealed record OcrResult(IReadOnlyList<OcrLine> Lines);

/// <param name="Text">The recognized text of the line.</param>
/// <param name="Box">The line's rectangle in pixels of the original image.</param>
/// <param name="Score">Recognizer confidence, 0 to 1.</param>
public sealed record OcrLine(string Text, PixelRect Box, float Score);

public readonly record struct PixelRect(int X, int Y, int Width, int Height);
