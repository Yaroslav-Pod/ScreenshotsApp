using System.Diagnostics;
using Screenshots.Core.Library;
using Screenshots.Core.Storage;

namespace Screenshots.Core.Search;

/// <summary>
/// What to search for. The filter, folder and subfolder mean the same as in <see cref="GalleryQuery"/>; there is no
/// sort, because results are ranked.
/// </summary>
/// <param name="Text">What the user typed.</param>
/// <param name="Filter">Only screenshots with this text state.</param>
/// <param name="FolderId">Only screenshots of this folder, or null.</param>
/// <param name="SubfolderPath">Only screenshots inside this directory, or null (compared as in the gallery).</param>
public sealed record SearchRequest(
    string Text,
    TextFilter Filter = TextFilter.All,
    long? FolderId = null,
    string? SubfolderPath = null)
{
    internal GalleryQuery ToGalleryQuery() => new(Filter, FolderId: FolderId, SubfolderPath: SubfolderPath);
}

/// <summary>One screenshot found by a search.</summary>
public sealed record SearchResultItem(LibraryScreenshot Screenshot);

/// <summary>The screenshots a search found, best first, and how long it took.</summary>
public sealed record SearchResults(IReadOnlyList<SearchResultItem> Items, TimeSpan Elapsed);

/// <summary>Finds screenshots by the words on them.</summary>
public sealed class SearchService
{
    private readonly SearchIndexRepository _index;
    private readonly TextAnalyzer _analyzer;
    private readonly SearchOptions _options;

    internal SearchService(SearchIndexRepository index, TextAnalyzer analyzer, SearchOptions options)
    {
        _index = index;
        _analyzer = analyzer;
        _options = options;
    }

    /// <summary>
    /// Screenshots that contain any word of the request (or a word that starts with it), most query words first, then
    /// newest. A request with no words gives no results.
    /// </summary>
    public async Task<SearchResults> SearchAsync(SearchRequest request, CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.StartNew();
        cancellationToken.ThrowIfCancellationRequested();

        var terms = _analyzer.Analyze(request.Text).Stems;
        var match = FtsQuery.Build(terms, _options);
        if (match is null)
        {
            return new SearchResults([], started.Elapsed);
        }

        var candidates = await _index.FindCandidatesAsync(match, request.ToGalleryQuery(), _options.CandidateLimit, cancellationToken);
        var items = SimpleRanking.Order(candidates, terms, _options)
            .Select(c => new SearchResultItem(LibraryService.ToScreenshot(c.Image)))
            .ToList();
        return new SearchResults(items, started.Elapsed);
    }
}
