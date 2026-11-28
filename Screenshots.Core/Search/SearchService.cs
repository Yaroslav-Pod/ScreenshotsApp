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
public sealed record SearchRequest(
    string Text,
    TextFilter Filter = TextFilter.All,
    long? FolderId = null,
    string? SubfolderPath = null)
{
    internal SearchFilters ToFilters() => new(Filter, FolderId, SubfolderPath);
}

/// <summary>One screenshot found by a search.</summary>
/// <param name="Score">The match, 0 to 100 (always above 0).</param>
/// <param name="Kind">How it matched; the app turns it into a label.</param>
/// <param name="FoundWords">How many query words the screenshot has (the k of "k of n words").</param>
/// <param name="QueryWords">How many words the query has (the n).</param>
public sealed record SearchResultItem(LibraryScreenshot Screenshot, double Score, MatchKind Kind, int FoundWords, int QueryWords);

/// <summary>The screenshots a search found, best first, and how long it took.</summary>
public sealed record SearchResults(IReadOnlyList<SearchResultItem> Items, TimeSpan Elapsed);

/// <summary>Finds screenshots by the words on them.</summary>
public sealed class SearchService
{
    private readonly QueryParser _parser;
    private readonly IReadOnlyList<IRetriever> _retrievers;
    private readonly ResultAssembler _assembler;

    internal SearchService(QueryParser parser, IEnumerable<IRetriever> retrievers, ResultAssembler assembler)
    {
        _parser = parser;
        _retrievers = [.. retrievers];
        _assembler = assembler;
    }

    /// <summary>
    /// True when <paramref name="text"/> has at least one word the search would look for. Text that has none (empty,
    /// blanks, only symbols) is not a search: <see cref="SearchAsync"/> finds nothing for it.
    /// </summary>
    public bool HasWords(string text) => _parser.Parse(text).Terms.Count > 0;

    /// <summary>
    /// Screenshots that match any word of the request, the best match first, then the newest modified. Each carries its
    /// score and how it matched. A request with no words gives no results.
    /// </summary>
    public async Task<SearchResults> SearchAsync(SearchRequest request, CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.StartNew();
        cancellationToken.ThrowIfCancellationRequested();

        var query = _parser.Parse(request.Text);
        if (query.Terms.Count == 0)
        {
            return new SearchResults([], started.Elapsed);
        }

        var filters = request.ToFilters();
        var hitsPerRetriever = new List<IReadOnlyList<RetrievedHit>>();
        foreach (var retriever in _retrievers.Where(r => r.IsAvailable))
        {
            hitsPerRetriever.Add(await retriever.RetrieveAsync(query, filters, cancellationToken));
        }

        var items = _assembler.Assemble(hitsPerRetriever)
            .Select(h => new SearchResultItem(h.Screenshot, h.Score, h.Kind, h.FoundWords, h.QueryWords))
            .ToList();
        return new SearchResults(items, started.Elapsed);
    }
}
