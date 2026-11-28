using Screenshots.Core.Storage;

namespace Screenshots.Core.Search;

/// <summary>
/// The words of a search that are in one screenshot, as places in its text. It does what the retriever does for one
/// candidate (score the stored words with <see cref="MatchScorer"/>), then maps the found words back to the original text of
/// the OCR lines. It reads one screenshot, so the app can ask it for the one that is shown.
/// </summary>
internal sealed class FoundTextFinder
{
    private static readonly char[] Space = [' '];

    private readonly QueryParser _parser;
    private readonly SearchIndexRepository _index;
    private readonly OcrRepository _ocr;
    private readonly SearchOptions _options;

    public FoundTextFinder(QueryParser parser, SearchIndexRepository index, OcrRepository ocr, SearchOptions options)
    {
        _parser = parser;
        _index = index;
        _ocr = ocr;
        _options = options;
    }

    /// <summary>
    /// Null when the screenshot is no result of this search (a quoted phrase is missing, no word is found), when it has no
    /// search row or no lines, or when the index does not describe the lines any more (a new OCR result that the search stage
    /// has not indexed yet): a mark must never land on the wrong word.
    /// </summary>
    public async Task<FoundText?> FindAsync(string searchText, long imageId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var query = _parser.Parse(searchText);
        if (query.Terms.Count == 0)
        {
            return null;
        }

        var indexed = await _index.GetAsync(imageId, cancellationToken);
        if (indexed is null)
        {
            return null;
        }

        var lines = await _ocr.GetLinesAsync(imageId, cancellationToken);
        if (lines.Count == 0)
        {
            return null;
        }

        var words = indexed.Words.Split(Space, StringSplitOptions.RemoveEmptyEntries);
        var stems = indexed.Stems.Split(Space, StringSplitOptions.RemoveEmptyEntries);
        var lineTexts = lines.Select(line => line.Text).ToList();
        var located = WordLocator.Locate(lineTexts);
        if (!located.Select(word => word.Word).SequenceEqual(words, StringComparer.Ordinal))
        {
            return null;
        }

        var score = MatchScorer.Score(query, words, stems, _options, collectPositions: true);
        return score.Score > 0 ? FoundText.Build(lineTexts, located, score.Positions) : null;
    }
}
