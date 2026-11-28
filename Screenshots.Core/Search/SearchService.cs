using System.Diagnostics;
using Screenshots.Core.Abstractions;
using Screenshots.Core.Library;

namespace Screenshots.Core.Search;

/// <summary>
/// What to search for. The filter, folder and subfolder mean the same as in <see cref="GalleryQuery"/>; there is no
/// sort, because results are ranked.
/// </summary>
/// <param name="Text">
/// What the user typed. A space after the last word means the user has finished it; without one the last word may still be
/// typed, so the text must not be trimmed at the end.
/// </param>
/// <param name="Filter">Only screenshots with this text state.</param>
/// <param name="FolderId">Only screenshots of this folder, or null.</param>
/// <param name="SubfolderPath">Only screenshots inside this directory, or null (compared as in the gallery).</param>
/// <param name="Sort">
/// How the screenshots inside each group are ordered, as in the gallery; null (the default) is by relevance. The groups keep
/// their order (by best score) whatever the sort.
/// </param>
/// <param name="Direction">The direction of <paramref name="Sort"/>; not used for relevance.</param>
public sealed record SearchRequest(
    string Text,
    TextFilter Filter = TextFilter.All,
    long? FolderId = null,
    string? SubfolderPath = null,
    GallerySort? Sort = null,
    SortDirection Direction = SortDirection.Descending)
{
    internal SearchFilters ToFilters() => new(Filter, FolderId, SubfolderPath);
}

/// <summary>One screenshot found by a search.</summary>
/// <param name="Score">The match, 0 to 100 (always above 0).</param>
/// <param name="Kind">How it matched; the app turns it into a label.</param>
/// <param name="FoundWords">How many query words the screenshot has (the k of "k of n words").</param>
/// <param name="QueryWords">How many words the query has (the n).</param>
public sealed record SearchResultItem(LibraryScreenshot Screenshot, double Score, MatchKind Kind, int FoundWords, int QueryWords);

/// <summary>
/// The screenshots that share one kind of match (a partial match: one number of words found), best score first. The items are
/// in the order of the request's sort.
/// </summary>
/// <param name="Kind">How the screenshots of the group matched.</param>
/// <param name="FoundWords">How many query words each of them has (the k of "k of n words").</param>
/// <param name="QueryWords">How many words the query has (the n).</param>
/// <param name="BestScore">The highest score in the group; the groups are ordered by it.</param>
public sealed record SearchResultGroup(MatchKind Kind, int FoundWords, int QueryWords, double BestScore, IReadOnlyList<SearchResultItem> Items);

/// <summary>
/// The screenshots a search found and how long it took. <see cref="Groups"/> is the result as it is shown; <see cref="Items"/>
/// is the same screenshots as one list, the groups one after another.
/// </summary>
public sealed record SearchResults(IReadOnlyList<SearchResultItem> Items, IReadOnlyList<SearchResultGroup> Groups, TimeSpan Elapsed);

/// <summary>Finds screenshots by the words on them.</summary>
public sealed class SearchService
{
    private readonly QueryParser _parser;
    private readonly IReadOnlyList<IRetriever> _retrievers;
    private readonly ResultAssembler _assembler;
    private readonly FoundTextFinder _foundTextFinder;

    internal SearchService(QueryParser parser, IEnumerable<IRetriever> retrievers, ResultAssembler assembler, FoundTextFinder foundTextFinder)
    {
        _parser = parser;
        _retrievers = [.. retrievers];
        _assembler = assembler;
        _foundTextFinder = foundTextFinder;
    }

    /// <summary>
    /// The text of one screenshot with the words of a search marked: what the info panel and Detail show for a search result.
    /// Reads that screenshot only. Same words and same quote rule as <see cref="SearchAsync"/>, so it is not null exactly for
    /// the screenshots the search finds. Null when the screenshot does not match, is not indexed (yet), has no text, or the
    /// index is older than its text.
    /// </summary>
    /// <param name="searchText">The text the search was made with (with the space after the last word, if there was one).</param>
    public Task<FoundText?> FindFoundTextAsync(string searchText, long imageId, CancellationToken cancellationToken = default) =>
        _foundTextFinder.FindAsync(searchText, imageId, cancellationToken);

    /// <summary>
    /// True when <paramref name="text"/> has at least one word the search would look for. Text that has none (empty,
    /// blanks, only symbols) is not a search: <see cref="SearchAsync"/> finds nothing for it.
    /// </summary>
    public bool HasWords(string text) => _parser.Parse(text).Terms.Count > 0;

    /// <summary>
    /// Screenshots that match any word of the request, in groups by kind of match (the best score first), and inside a group by
    /// relevance (score, then newest modified) or the request's sort. Each carries its score and how it matched. A request
    /// with no words gives no results.
    /// </summary>
    public async Task<SearchResults> SearchAsync(SearchRequest request, CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.StartNew();
        cancellationToken.ThrowIfCancellationRequested();

        var query = _parser.Parse(request.Text);
        if (query.Terms.Count == 0)
        {
            return new SearchResults([], [], started.Elapsed);
        }

        var filters = request.ToFilters();
        var hitsPerRetriever = new List<IReadOnlyList<RetrievedHit>>();
        foreach (var retriever in _retrievers.Where(r => r.IsAvailable))
        {
            hitsPerRetriever.Add(await retriever.RetrieveAsync(query, filters, cancellationToken));
        }

        var groups = ResultGrouper.Group(_assembler.Assemble(hitsPerRetriever), request.Sort, request.Direction);
        return new SearchResults(ResultGrouper.Flatten(groups), groups, started.Elapsed);
    }
}
