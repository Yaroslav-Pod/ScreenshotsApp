using Screenshots.Core.Abstractions;
using Snowball;

namespace Screenshots.Core.Search.Stemming;

/// <summary>One language of the Snowball stemmers (the generated code in <c>Snowball/</c>) as an <see cref="IStemmer"/>.</summary>
internal sealed class SnowballStemmer : IStemmer
{
    // What Snowball's rules are written for; the index keeps TextNormalizer.IndexApostrophe instead.
    private const char SnowballApostrophe = '\'';

    private readonly Stemmer _stemmer;

    // A Snowball stemmer keeps the word it is working on (a buffer, a cursor, slice marks) inside itself, so two threads
    // in one object would corrupt each other's word. One lock per stemmer: a stem takes microseconds and there are only
    // two callers (the indexing loop and a search), so a lock is cheaper and simpler than an object per call or per thread.
    private readonly object _gate = new();

    private SnowballStemmer(string language, Stemmer stemmer)
    {
        Language = language;
        _stemmer = stemmer;
    }

    public string Language { get; }

    public static SnowballStemmer Ukrainian() => new("uk", new UkrainianStemmer());

    public static SnowballStemmer Russian() => new("ru", new RussianStemmer());

    public static SnowballStemmer English() => new("en", new EnglishStemmer());

    public string Stem(string word)
    {
        if (word.Length == 0)
        {
            return word;
        }

        var forSnowball = word.Replace(TextNormalizer.IndexApostrophe, SnowballApostrophe);
        string stem;
        lock (_gate)
        {
            stem = _stemmer.Stem(forSnowball);
        }

        return stem.Length == 0 ? word : stem.Replace(SnowballApostrophe, TextNormalizer.IndexApostrophe);
    }
}
