using Screenshots.Core.Search.Stemming;

namespace Screenshots.Core.Search;

/// <summary>Builds the FTS5 MATCH text for the candidate query from the stems of what the user typed.</summary>
internal static class FtsQuery
{
    /// <summary>
    /// Every distinct stem becomes a quoted term (so "c++", "NOT" or a quote typed by the user are plain text, never FTS
    /// syntax), with a trailing <c>*</c> from <see cref="SearchOptions.PrefixMinLength"/> characters up. A word with two
    /// stems ("a|b") gives two terms. Terms are joined with OR. Null when there is no term.
    /// </summary>
    public static string? Build(IEnumerable<string> stems, SearchOptions? options = null)
    {
        var prefixMinLength = (options ?? new SearchOptions()).PrefixMinLength;
        var terms = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var stem in stems.SelectMany(s => s.Split(StemmerSelector.Alternative)))
        {
            if (stem.Length == 0 || !seen.Add(stem))
            {
                continue;
            }

            var quoted = "\"" + stem.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
            terms.Add(stem.Length >= prefixMinLength ? quoted + "*" : quoted);
        }

        return terms.Count == 0 ? null : string.Join(" OR ", terms);
    }
}
