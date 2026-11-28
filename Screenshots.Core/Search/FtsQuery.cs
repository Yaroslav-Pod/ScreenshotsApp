using Screenshots.Core.Abstractions;

namespace Screenshots.Core.Search;

/// <summary>Builds the FTS5 MATCH text for the candidate query from the stems of what the user typed.</summary>
internal static class FtsQuery
{
    /// <summary>
    /// Every distinct stem becomes a quoted term (so "c++", "NOT" or a quote typed by the user are plain text, never FTS
    /// syntax). What the term matches depends on the stem's length (all numbers are in <see cref="SearchOptions"/>):
    /// <list type="bullet">
    /// <item>6 letters or more: the stem without its last two letters, as a prefix, so a similar stem that differs near the end is a candidate;</item>
    /// <item>5 letters: the stem as a prefix, so a similar stem that extends it is a candidate;</item>
    /// <item>shorter: the exact stem, so <c>нов</c> never finds <c>новин</c>; only the word still being typed uses a prefix, from 3 letters.</item>
    /// </list>
    /// A word with two stems ("a|b") gives two terms. Terms are joined with OR. Null when there is no term.
    /// </summary>
    public static string? Build(ParsedQuery query, SearchOptions? options = null)
    {
        var settings = options ?? new SearchOptions();
        var terms = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var term in query.Terms)
        {
            foreach (var stem in term.Stems)
            {
                if (stem.Length == 0)
                {
                    continue;
                }

                var text = TermFor(stem, term.IsBeingTyped, settings);
                if (seen.Add(text))
                {
                    terms.Add(text);
                }
            }
        }

        return terms.Count == 0 ? null : string.Join(" OR ", terms);
    }

    private static string TermFor(string stem, bool isBeingTyped, SearchOptions options)
    {
        string text;
        bool prefix;
        if (stem.Length >= options.StemTrimMinLength && stem.Length > options.StemTrimLength)
        {
            text = stem[..^options.StemTrimLength];
            prefix = true;
        }
        else if (stem.Length >= options.SimilarStemMinShared)
        {
            text = stem;
            prefix = true;
        }
        else
        {
            text = stem;
            prefix = isBeingTyped && stem.Length >= options.PrefixMinLength;
        }

        var quoted = "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        return prefix ? quoted + "*" : quoted;
    }
}
