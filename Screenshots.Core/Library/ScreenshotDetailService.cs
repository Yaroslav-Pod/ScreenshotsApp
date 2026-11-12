using Screenshots.Core.Abstractions;
using Screenshots.Core.Pipeline;
using Screenshots.Core.Stages;
using Screenshots.Core.Storage;

namespace Screenshots.Core.Library;

/// <summary>
/// One screenshot together with its recognized text and the reason the text may be missing. It joins
/// the library, the OCR lines and the stage queue, so any page that has a screenshot id can show it.
/// </summary>
public sealed class ScreenshotDetailService
{
    private readonly LibraryService _library;
    private readonly OcrRepository _ocr;
    private readonly StageRepository _stages;
    private readonly IOcrEngine? _engine;

    /// <param name="engine">The registered engine, or null when the app has none.</param>
    internal ScreenshotDetailService(LibraryService library, OcrRepository ocr, StageRepository stages, IOcrEngine? engine)
    {
        _library = library;
        _ocr = ocr;
        _stages = stages;
        _engine = engine;
    }

    /// <summary>The screenshot with its text, or null when it is not in the library (any more). Does not touch the image file.</summary>
    public async Task<ScreenshotDetail?> GetDetailAsync(long id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var screenshot = await _library.GetScreenshotAsync(id, cancellationToken);
        if (screenshot is null)
        {
            return null;
        }

        // The queue row is read before the lines. The stage stores the lines first and marks itself
        // Done after, so a row that says Done always finds its lines; the other order could pair
        // "no lines yet" with a Done row that arrived in between.
        var rows = await _stages.GetRowsAsync(id, cancellationToken);
        var lines = await _ocr.GetLinesAsync(id, cancellationToken);
        rows.TryGetValue(OcrStage.StageName, out var row);

        return new ScreenshotDetail(screenshot, ToTextState(row, lines.Count), lines);
    }

    private TextState ToTextState(StageRow? row, int lineCount)
    {
        // Lines of an older engine version stay readable until the new version replaces them.
        if (lineCount > 0)
        {
            return TextState.Read;
        }

        if (row?.State == StageState.Done)
        {
            return TextState.NoTextFound;
        }

        if (row is { State: StageState.Failed } && row.Attempts >= StageRunner.MaxAttempts)
        {
            return TextState.Failed;
        }

        return _engine?.IsAvailable == true ? TextState.NotReadYet : TextState.ModelMissing;
    }
}
