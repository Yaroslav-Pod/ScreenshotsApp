using Screenshots.Core.Abstractions;
using Screenshots.Core.Search.Stemming;

namespace Screenshots.Core.Search;

/// <summary>How well one screenshot matches a query: 0 to 100, how it matched, and how many of the query words it has.</summary>
internal sealed record MatchScore(double Score, MatchKind Kind, int FoundWords, int QueryWords);

/// <summary>
/// q of a query word against a screenshot word, remembered for the length of one query: screenshots repeat the same words,
/// and q depends only on the query word, the screenshot word and its stems.
/// </summary>
internal sealed class QualityCache
{
    private readonly Dictionary<(int Term, string Word, string Stems), double> _values = [];

    public bool TryGet(int term, string word, string stems, out double quality) => _values.TryGetValue((term, word, stems), out quality);

    public void Add(int term, string word, string stems, double quality) => _values[(term, word, stems)] = quality;
}

/// <summary>
/// The match score of a screenshot (search-design 5.5 and 7): the quality q of each query word against each screenshot word,
/// then C (coverage), P (phrase) and O (order) from the table of q. Pure: the same input gives the same result.
/// </summary>
internal static class MatchScorer
{
    private static readonly char[] Alternatives = [StemmerSelector.Alternative];

    /// <summary>
    /// q of <paramref name="term"/> against a screenshot word. <paramref name="stems"/> is the stored entry of that word, "a"
    /// or "a|b". The best of: same word 1.0, same stem, similar stem, a word that starts with the word being typed.
    /// </summary>
    public static double Quality(QueryTerm term, string word, string stems, SearchOptions options)
    {
        if (string.Equals(word, term.Word, StringComparison.Ordinal))
        {
            return 1.0;
        }

        var best = 0.0;
        foreach (var screenshotStem in stems.Split(Alternatives, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var queryStem in term.Stems)
            {
                if (string.Equals(queryStem, screenshotStem, StringComparison.Ordinal))
                {
                    best = Math.Max(best, options.SameStemQuality);
                }
                else if (AreSimilar(queryStem, screenshotStem, options))
                {
                    best = Math.Max(best, options.SimilarStemQuality);
                }
            }
        }

        if (term.IsBeingTyped && word.StartsWith(term.Word, StringComparison.Ordinal))
        {
            best = Math.Max(best, options.TypedWordQuality);
        }

        return best;
    }

    // Different stems that share the first SimilarStemMinShared letters, and one is the start of the other or they have the
    // same length and differ only in the last letter.
    private static bool AreSimilar(string a, string b, SearchOptions options)
    {
        var shared = 0;
        var limit = Math.Min(a.Length, b.Length);
        while (shared < limit && a[shared] == b[shared])
        {
            shared++;
        }

        if (shared < options.SimilarStemMinShared)
        {
            return false;
        }

        return a.Length == b.Length ? shared == a.Length - 1 : shared == limit;
    }

    /// <param name="words">The words of the screenshot in reading order.</param>
    /// <param name="stems">One stored stem entry per word, at the same positions.</param>
    /// <param name="cache">Remembers q for the length of one query; optional.</param>
    public static MatchScore Score(
        ParsedQuery query,
        IReadOnlyList<string> words,
        IReadOnlyList<string> stems,
        SearchOptions options,
        QualityCache? cache = null)
    {
        var terms = query.Terms;
        var n = terms.Count;
        var m = Math.Min(words.Count, stems.Count);
        if (n == 0 || m == 0)
        {
            return new MatchScore(0, MatchKind.Partial, 0, n);
        }

        var q = new double[n, m];
        var found = 0;
        var coverageSum = 0.0;
        for (var j = 0; j < n; j++)
        {
            var best = 0.0;
            for (var i = 0; i < m; i++)
            {
                q[j, i] = QualityOf(terms[j], j, words[i], stems[i], options, cache);
                best = Math.Max(best, q[j, i]);
            }

            if (best > 0)
            {
                found++;
                coverageSum += best;
            }
        }

        if (found == 0)
        {
            return new MatchScore(0, MatchKind.Partial, 0, n);
        }

        var (phraseSum, fullPhrase, fullExactPhrase) = LongestRun(q, n, m);
        var (orderSum, fullChain) = BestChain(q, n, m, options.OrderMaxStep);

        var score = 100 * (options.CoverageWeight * coverageSum / n
            + options.PhraseWeight * phraseSum / n
            + options.OrderWeight * orderSum / n);

        var kind = n == 1
            ? OneWordKind(coverageSum, options)
            : fullPhrase
                ? (fullExactPhrase ? MatchKind.ExactPhrase : MatchKind.PhraseOtherForms)
                : fullChain
                    ? MatchKind.AllWordsInOrder
                    : found == n ? MatchKind.AllWords : MatchKind.Partial;

        // Rounded so that two screenshots with the same match have the same score whatever the order of the additions.
        return new MatchScore(Math.Round(score, 4), kind, found, n);
    }

    private static double QualityOf(QueryTerm term, int index, string word, string stems, SearchOptions options, QualityCache? cache)
    {
        if (cache is null)
        {
            return Quality(term, word, stems, options);
        }

        if (!cache.TryGet(index, word, stems, out var quality))
        {
            quality = Quality(term, word, stems, options);
            cache.Add(index, word, stems, quality);
        }

        return quality;
    }

    private static MatchKind OneWordKind(double quality, SearchOptions options) =>
        quality >= 1.0 ? MatchKind.ExactWord : quality >= options.SameStemQuality ? MatchKind.OtherForm : MatchKind.SimilarWord;

    // P: the run of consecutive query words found as consecutive screenshot words with the largest sum of q. Also whether a run
    // covers all n words, and whether one does with every q = 1.0.
    private static (double Sum, bool Full, bool FullExact) LongestRun(double[,] q, int n, int m)
    {
        var sum = new double[n, m];
        var length = new int[n, m];
        var exactLength = new int[n, m];
        var best = 0.0;
        var full = false;
        var fullExact = false;
        for (var j = 0; j < n; j++)
        {
            for (var i = 0; i < m; i++)
            {
                if (q[j, i] <= 0)
                {
                    continue;
                }

                var hasPrevious = j > 0 && i > 0;
                sum[j, i] = q[j, i] + (hasPrevious ? sum[j - 1, i - 1] : 0);
                length[j, i] = 1 + (hasPrevious ? length[j - 1, i - 1] : 0);
                exactLength[j, i] = q[j, i] >= 1.0 ? 1 + (hasPrevious ? exactLength[j - 1, i - 1] : 0) : 0;

                best = Math.Max(best, sum[j, i]);
                full |= length[j, i] == n;
                fullExact |= exactLength[j, i] == n;
            }
        }

        return (best, full, fullExact);
    }

    // O: the chain of query words j1 < j2 < ... found at screenshot positions i1 < i2 < ... that are at most maxStep apart, with
    // the largest sum of q. Also whether some chain has all n words (the chain with the largest sum may be a shorter one).
    private static (double Sum, bool Full) BestChain(double[,] q, int n, int m, int maxStep)
    {
        var sum = new double[n, m];
        var length = new int[n, m];
        var bestSum = 0.0;
        var bestLength = 0;
        for (var j = 0; j < n; j++)
        {
            for (var i = 0; i < m; i++)
            {
                if (q[j, i] <= 0)
                {
                    continue;
                }

                var previousSum = 0.0;
                var previousLength = 0;
                for (var earlier = 0; earlier < j; earlier++)
                {
                    for (var position = Math.Max(0, i - maxStep); position < i; position++)
                    {
                        previousSum = Math.Max(previousSum, sum[earlier, position]);
                        previousLength = Math.Max(previousLength, length[earlier, position]);
                    }
                }

                sum[j, i] = q[j, i] + previousSum;
                length[j, i] = 1 + previousLength;
                bestSum = Math.Max(bestSum, sum[j, i]);
                bestLength = Math.Max(bestLength, length[j, i]);
            }
        }

        return (bestSum, bestLength == n);
    }
}
