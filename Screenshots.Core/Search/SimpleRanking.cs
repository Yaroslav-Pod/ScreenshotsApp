using Screenshots.Core.Search.Stemming;
using Screenshots.Core.Storage;

namespace Screenshots.Core.Search;

/// <summary>A screenshot the index found for a query, with its stored stems (for ranking).</summary>
internal sealed record SearchCandidate(ImageRow Image, string Stems);

/// <summary>
/// The order of the results until there is a match score: the most distinct query words found, then the newest
/// modified, then the highest id. This is the only place that decides the order; the scorer replaces it.
/// </summary>
internal static class SimpleRanking
{
    private static readonly char[] StemSeparators = [' ', StemmerSelector.Alternative];

    public static List<SearchCandidate> Order(
        IEnumerable<SearchCandidate> candidates,
        IReadOnlyList<string> terms,
        SearchOptions? options = null) =>
    [
        .. candidates
            .Select(c => (Candidate: c, Count: CountMatches(c.Stems, terms, options)))
            .OrderByDescending(x => x.Count)
            .ThenByDescending(x => x.Candidate.Image.Mtime)
            .ThenByDescending(x => x.Candidate.Image.Id)
            .Select(x => x.Candidate),
    ];

    /// <summary>
    /// How many distinct query words match at least one stored stem: the stem equals the term, or the term is long
    /// enough for a prefix and the stem starts with it (the same rule as the index query). A word with two stems
    /// ("a|b"), on either side, is found when either stem is, and counts once.
    /// </summary>
    public static int CountMatches(string stems, IReadOnlyList<string> terms, SearchOptions? options = null)
    {
        var prefixMinLength = (options ?? new SearchOptions()).PrefixMinLength;
        var tokens = stems.Split(StemSeparators, StringSplitOptions.RemoveEmptyEntries);
        return terms
            .Distinct(StringComparer.Ordinal)
            .Count(term => term.Split(StemmerSelector.Alternative, StringSplitOptions.RemoveEmptyEntries).Any(alternative =>
                tokens.Any(token =>
                    string.Equals(token, alternative, StringComparison.Ordinal)
                    || (alternative.Length >= prefixMinLength && token.StartsWith(alternative, StringComparison.Ordinal)))));
    }
}
