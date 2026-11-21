namespace Screenshots.Core.Search;

/// <summary>
/// A text as words and stems. <see cref="Stems"/> has one entry per word, at the same position.
/// </summary>
internal sealed record AnalyzedText(IReadOnlyList<string> Words, IReadOnlyList<string> Stems);

/// <summary>
/// Text to index terms: normalize, split into words, stem each word. The index and the query both go through
/// here, so a word is stored and searched in the same form.
/// </summary>
internal sealed class TextAnalyzer
{
    public AnalyzedText Analyze(string text)
    {
        var words = TextNormalizer.Split(TextNormalizer.Normalize(text));
        var stems = new List<string>(words.Count);
        foreach (var word in words)
        {
            stems.Add(StemOf(word));
        }

        return new AnalyzedText(words, stems);
    }

    /// <summary>The words (or stems) as the text stored in <c>search_text</c>: separated by one space.</summary>
    public static string Join(IEnumerable<string> items) => string.Join(' ', items);

    // The one place a stemmer plugs in. Until there is one, a word is its own stem.
    private static string StemOf(string word) => word;
}
