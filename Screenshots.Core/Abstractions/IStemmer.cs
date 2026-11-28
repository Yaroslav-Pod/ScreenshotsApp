namespace Screenshots.Core.Abstractions;

/// <summary>
/// Cuts a word down to its stem for one language, so that the forms of a word (<c>скриншот</c>, <c>скриншоти</c>,
/// <c>скриншотів</c>) give the same stem. Implementations must be safe to call from several threads: the indexing loop
/// and a search can stem words at the same time.
/// </summary>
public interface IStemmer
{
    /// <summary>The language this stemmer is for: <c>uk</c>, <c>ru</c> or <c>en</c>.</summary>
    string Language { get; }

    /// <summary>
    /// The stem of a word in the form the index stores it: lower case, with U+02BC as the apostrophe. The stem is returned
    /// in the same form.
    /// </summary>
    string Stem(string word);
}
