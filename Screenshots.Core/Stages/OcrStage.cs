using Screenshots.Core.Abstractions;
using Screenshots.Core.Storage;

namespace Screenshots.Core.Stages;

/// <summary>
/// Reads the text of a screenshot with the <see cref="IOcrEngine"/> and stores its lines in <c>ocr_lines</c>.
/// Without an engine, or while the engine has no model, the stage is unavailable and the other stages carry on.
/// </summary>
/// <remarks>
/// Every line is kept, including one-character lines: the table is what the search index is rebuilt from,
/// so deciding what is noise belongs to the index, not to the stored text.
/// </remarks>
internal sealed class OcrStage : IPipelineStage
{
    /// <summary>The name this stage's queue rows are stored under.</summary>
    public const string StageName = "ocr";

    private readonly IOcrEngine? _engine;
    private readonly OcrRepository _ocr;

    /// <param name="engine">The registered engine, or null when the app has none.</param>
    public OcrStage(IOcrEngine? engine, OcrRepository ocr)
    {
        _engine = engine;
        _ocr = ocr;
    }

    public string Name => StageName;

    /// <summary>Follows the engine, so a new model or new post-processing reads every screenshot again.</summary>
    public int Version => _engine?.Version ?? 0;

    public bool IsAvailable => _engine?.IsAvailable == true;

    public async Task RunAsync(ImageRef image, CancellationToken cancellationToken)
    {
        var engine = _engine ?? throw new InvalidOperationException("No OCR engine is registered.");
        var result = await engine.RecognizeAsync(image.Path, cancellationToken);
        await _ocr.ReplaceLinesAsync(image.Id, $"{engine.Name}:{engine.Version}", result.Lines, cancellationToken);
    }
}
