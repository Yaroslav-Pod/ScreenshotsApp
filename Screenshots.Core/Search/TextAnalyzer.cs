using Screenshots.Core.Search.Stemming;

namespace Screenshots.Core.Search;

/// <summary>
/// A text as words and stems. <see cref="Stems"/> has one entry per word, at the same position; an entry with two stems
/// is written "a|b".
/// </summary>
internal sealed record AnalyzedText(IReadOnlyList<string> Words, IReadOnlyList<string> Stems);

/// <summary>
/// Text to index terms: normalize, split into words, stem each word. The index and the query both go through
/// here, so a word is stored and searched in the same form.
/// </summary>
internal sealed class TextAnalyzer
{
    private readonly StemmerSelector _selector;

    /// <summary>An analyzer with the Snowball stemmers for Ukrainian, Russian and English.</summary>
    public TextAnalyzer()
        : this(StemmerSelector.CreateDefault())
    {
    }

    public TextAnalyzer(StemmerSelector selector)
    {
        _selector = selector;
    }

    /// <summary>
    /// For text that is indexed: a Cyrillic word with no letter of its own language takes the language of the whole text.
    /// </summary>
    public AnalyzedText Analyze(string text) => Analyze(text, useTextLanguage: true);

    /// <summary>
    /// For what the user typed: there is no text around a query word, so an unclear Cyrillic word gets both stems.
    /// </summary>
    public AnalyzedText AnalyzeQuery(string text) => Analyze(text, useTextLanguage: false);

    /// <summary>The words (or stems) as the text stored in <c>search_text</c>: separated by one space.</summary>
    public static string Join(IEnumerable<string> items) => string.Join(' ', items);

    private AnalyzedText Analyze(string text, bool useTextLanguage)
    {
        var words = TextNormalizer.Split(TextNormalizer.Normalize(text));
        var language = useTextLanguage ? _selector.DetectLanguage(words) : TextLanguage.Unknown;
        var stems = new List<string>(words.Count);
        foreach (var word in words)
        {
            stems.Add(_selector.Stem(word, language));
        }

        return new AnalyzedText(words, stems);
    }
}
