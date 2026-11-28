using Screenshots.Core.Abstractions;
using Screenshots.Core.Library;
using Screenshots.Core.Storage;

namespace Screenshots.Core.Search;

/// <summary>
/// Finds screenshots by their words: the FTS5 index gives the candidates that have any stem of the query (up to
/// <see cref="SearchOptions.CandidateLimit"/>, best BM25 first), then <see cref="MatchScorer"/> scores each one. A candidate
/// that scores 0 is not a result.
/// </summary>
internal sealed class FtsWordRetriever : IRetriever
{
    private static readonly char[] Space = [' '];

    private readonly SearchIndexRepository _index;
    private readonly SearchOptions _options;

    public FtsWordRetriever(SearchIndexRepository index, SearchOptions options)
    {
        _index = index;
        _options = options;
    }

    public bool IsAvailable => true;

    public async Task<IReadOnlyList<RetrievedHit>> RetrieveAsync(
        ParsedQuery query,
        SearchFilters filters,
        CancellationToken cancellationToken = default)
    {
        var match = FtsQuery.Build(query, _options);
        if (match is null)
        {
            return [];
        }

        var candidates = await _index.FindCandidatesAsync(match, filters.ToGalleryQuery(), _options.CandidateLimit, cancellationToken);

        var cache = new QualityCache();
        var hits = new List<RetrievedHit>();
        foreach (var candidate in candidates)
        {
            var words = candidate.Words.Split(Space, StringSplitOptions.RemoveEmptyEntries);
            var stems = candidate.Stems.Split(Space, StringSplitOptions.RemoveEmptyEntries);
            var score = MatchScorer.Score(query, words, stems, _options, cache);
            if (score.Score > 0)
            {
                hits.Add(new RetrievedHit(LibraryService.ToScreenshot(candidate.Image), score.Score, score.Kind, score.FoundWords, score.QueryWords));
            }
        }

        return hits;
    }
}
