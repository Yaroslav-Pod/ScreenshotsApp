using Screenshots.Core.Abstractions;
using Screenshots.Core.Library;

namespace Screenshots.Core.Search;

/// <summary>
/// Puts the assembled hits into groups, one per label (a partial match has one group per number of words found). The groups are
/// ordered by their best score, so a better score always shows first whatever its label (an "All words" group with 86.7 before
/// an "All words, in order" group with 83.3); equal scores fall back to the kind, then to more words found. Inside a group the
/// hits keep the order they came in (the relevance order) unless a sort is given.
/// </summary>
internal static class ResultGrouper
{
    public static IReadOnlyList<SearchResultGroup> Group(IReadOnlyList<RetrievedHit> hits, GallerySort? sort, SortDirection direction)
    {
        var comparer = sort is { } chosen ? ScreenshotOrder.For(chosen, direction) : null;

        return
        [
            .. hits
                .GroupBy(hit => (hit.Kind, Found: hit.Kind == MatchKind.Partial ? hit.FoundWords : 0))
                .Select(group => ToGroup(group.ToList(), comparer))
                .OrderByDescending(group => group.BestScore)
                .ThenBy(group => group.Kind)
                .ThenByDescending(group => group.FoundWords),
        ];
    }

    /// <summary>The items of every group, one group after another: the order the results are shown in.</summary>
    public static IReadOnlyList<SearchResultItem> Flatten(IReadOnlyList<SearchResultGroup> groups) =>
        [.. groups.SelectMany(group => group.Items)];

    private static SearchResultGroup ToGroup(List<RetrievedHit> hits, IComparer<LibraryScreenshot>? comparer)
    {
        IEnumerable<SearchResultItem> items = hits.Select(hit => new SearchResultItem(hit.Screenshot, hit.Score, hit.Kind, hit.FoundWords, hit.QueryWords));
        if (comparer is not null)
        {
            items = items.OrderBy(item => item.Screenshot, comparer);
        }

        return new SearchResultGroup(hits[0].Kind, hits[0].FoundWords, hits[0].QueryWords, hits.Max(hit => hit.Score), [.. items]);
    }
}
