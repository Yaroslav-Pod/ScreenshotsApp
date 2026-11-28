using Screenshots.Core.Abstractions;

namespace Screenshots.Core.Search.Stemming;

/// <summary>The language of a whole text, as far as its letters show it.</summary>
internal enum TextLanguage
{
    Unknown,
    Ukrainian,
    Russian,
}

/// <summary>
/// Chooses the stemmer for a word (search-design 5.4): Latin letters give English; і ї є ґ give Ukrainian; ы э ъ give
/// Russian; any other Cyrillic word follows the language of the whole text, and with no clear language gets both stems,
/// written <c>a|b</c> (one entry, so the word keeps its position). A word with digits or symbols, or in another script,
/// is not stemmed.
/// </summary>
internal sealed class StemmerSelector
{
    private const string UkrainianMarkers = "іїєґ";
    private const string RussianMarkers = "ыэъ";

    /// <summary>The separator between the two stems of an unclear word.</summary>
    public const char Alternative = '|';

    // A text is "clearly" Ukrainian or Russian when one language has at least this many times the marker letters of the other.
    private const int ClearlyMoreFrequentFactor = 2;

    private readonly Dictionary<string, IStemmer> _byLanguage;

    public StemmerSelector(IEnumerable<IStemmer> stemmers)
    {
        _byLanguage = stemmers.ToDictionary(s => s.Language, StringComparer.Ordinal);
    }

    /// <summary>The selector the app uses: Snowball for Ukrainian, Russian and English.</summary>
    public static StemmerSelector CreateDefault() =>
        new([SnowballStemmer.Ukrainian(), SnowballStemmer.Russian(), SnowballStemmer.English()]);

    /// <summary>
    /// The Ukrainian or Russian of a text, by counting the marker letters of all its words; <see cref="TextLanguage.Unknown"/>
    /// when neither is clearly more frequent.
    /// </summary>
    public TextLanguage DetectLanguage(IEnumerable<string> words)
    {
        var ukrainian = 0;
        var russian = 0;
        foreach (var word in words)
        {
            foreach (var c in word)
            {
                if (UkrainianMarkers.Contains(c, StringComparison.Ordinal))
                {
                    ukrainian++;
                }
                else if (RussianMarkers.Contains(c, StringComparison.Ordinal))
                {
                    russian++;
                }
            }
        }

        if (ukrainian > 0 && ukrainian >= ClearlyMoreFrequentFactor * russian)
        {
            return TextLanguage.Ukrainian;
        }

        return russian > 0 && russian >= ClearlyMoreFrequentFactor * ukrainian ? TextLanguage.Russian : TextLanguage.Unknown;
    }

    /// <summary>
    /// The stem of a word, or "a|b" with two stems. <paramref name="textLanguage"/> is the language of the text around the
    /// word, or <see cref="TextLanguage.Unknown"/> when there is none (a query).
    /// </summary>
    public string Stem(string word, TextLanguage textLanguage)
    {
        var script = ScriptOf(word);
        if (script == Script.Latin)
        {
            return StemWith("en", word);
        }

        if (script != Script.Cyrillic)
        {
            return word;
        }

        var language = LanguageOf(word);
        if (language == TextLanguage.Unknown)
        {
            language = textLanguage;
        }

        return language switch
        {
            TextLanguage.Ukrainian => StemWith("uk", word),
            TextLanguage.Russian => StemWith("ru", word),
            _ => Both(word),
        };
    }

    // The Ukrainian and the Russian stem, once if they are the same; only the one that exists if a stemmer is missing.
    private string Both(string word)
    {
        var stems = new List<string>(2);
        foreach (var language in new[] { "uk", "ru" })
        {
            if (!_byLanguage.TryGetValue(language, out var stemmer))
            {
                continue;
            }

            var stem = stemmer.Stem(word);
            if (!stems.Contains(stem))
            {
                stems.Add(stem);
            }
        }

        return stems.Count == 0 ? word : string.Join(Alternative, stems);
    }

    // A language with no stemmer leaves the word as it is.
    private string StemWith(string language, string word) =>
        _byLanguage.TryGetValue(language, out var stemmer) ? stemmer.Stem(word) : word;

    private static TextLanguage LanguageOf(string word)
    {
        var ukrainian = word.AsSpan().IndexOfAny(UkrainianMarkers.AsSpan()) >= 0;
        var russian = word.AsSpan().IndexOfAny(RussianMarkers.AsSpan()) >= 0;
        if (ukrainian == russian)
        {
            return TextLanguage.Unknown;
        }

        return ukrainian ? TextLanguage.Ukrainian : TextLanguage.Russian;
    }

    private enum Script
    {
        Latin,
        Cyrillic,
        None,
    }

    // Latin or Cyrillic only if every letter is, and the word has nothing but letters and the index apostrophe.
    private static Script ScriptOf(string word)
    {
        var latin = false;
        var cyrillic = false;
        foreach (var c in word)
        {
            if (c == TextNormalizer.IndexApostrophe)
            {
                continue;
            }

            if (c is >= 'a' and <= 'z' or >= 'À' and <= 'ɏ')
            {
                latin = true;
            }
            else if (c is >= 'Ѐ' and <= 'ӿ')
            {
                cyrillic = true;
            }
            else
            {
                return Script.None;
            }
        }

        return latin == cyrillic ? Script.None : latin ? Script.Latin : Script.Cyrillic;
    }
}
