using Screenshots.Core.Abstractions;
using Screenshots.Core.Search;
using Screenshots.Core.Storage;

namespace Screenshots.Core.Stages;

/// <summary>
/// Builds the search index of a screenshot from its stored OCR lines: words and stems into <c>search_text</c> and the
/// stems into <c>search_fts</c>. It follows the OCR engine's availability, so without a model its rows are
/// <c>Unavailable</c> rather than "done with nothing". A new OCR result removes this stage's queue row
/// (see <see cref="OcrRepository.ReplaceLinesAsync"/>), which is what makes it run again.
/// </summary>
internal sealed class SearchIndexStage : IPipelineStage
{
    /// <summary>The name this stage's queue rows are stored under.</summary>
    public const string StageName = "search";

    private readonly IOcrEngine? _engine;
    private readonly OcrRepository _ocr;
    private readonly SearchIndexRepository _index;
    private readonly TextAnalyzer _analyzer;

    /// <param name="engine">The OCR engine, only to know whether there is text to index; null when the app has none.</param>
    public SearchIndexStage(IOcrEngine? engine, OcrRepository ocr, SearchIndexRepository index, TextAnalyzer analyzer)
    {
        _engine = engine;
        _ocr = ocr;
        _index = index;
        _analyzer = analyzer;
    }

    public string Name => StageName;

    /// <summary>Bump when the normalizer or the analyzer changes; the index is rebuilt from the stored lines.</summary>
    public int Version => 2;

    public bool IsAvailable => _engine?.IsAvailable == true;

    public async Task RunAsync(ImageRef image, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var lines = await _ocr.GetLinesAsync(image.Id, cancellationToken);

        // A line break between lines, so an apostrophe never joins the end of one line to the start of the next.
        var analyzed = _analyzer.Analyze(string.Join('\n', lines.Select(l => l.Text)));
        await _index.ReplaceAsync(
            image.Id,
            TextAnalyzer.Join(analyzed.Words),
            TextAnalyzer.Join(analyzed.Stems),
            cancellationToken);
    }
}
