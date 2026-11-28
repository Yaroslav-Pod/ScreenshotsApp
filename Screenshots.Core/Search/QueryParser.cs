using Screenshots.Core.Abstractions;
using Screenshots.Core.Search.Stemming;

namespace Screenshots.Core.Search;

/// <summary>
/// What the user typed as a <see cref="ParsedQuery"/>: the words and their stems from the same analyzer the index uses.
/// The last word is "being typed" when the text ends in a word character, so a space after it means it is finished.
/// </summary>
internal sealed class QueryParser
{
    private readonly TextAnalyzer _analyzer;

    public QueryParser(TextAnalyzer analyzer)
    {
        _analyzer = analyzer;
    }

    public ParsedQuery Parse(string text)
    {
        var analyzed = _analyzer.AnalyzeQuery(text);
        var lastIsBeingTyped = EndsInWordCharacter(text);
        var terms = new List<QueryTerm>(analyzed.Words.Count);
        for (var i = 0; i < analyzed.Words.Count; i++)
        {
            terms.Add(new QueryTerm(
                analyzed.Words[i],
                analyzed.Stems[i].Split(StemmerSelector.Alternative, StringSplitOptions.RemoveEmptyEntries),
                IsBeingTyped: lastIsBeingTyped && i == analyzed.Words.Count - 1));
        }

        return new ParsedQuery(terms);
    }

    // The characters a word can end with: letters and digits, and the # and + of "c#" and "c++".
    private static bool EndsInWordCharacter(string text)
    {
        if (text.Length == 0)
        {
            return false;
        }

        var last = text[^1];
        return char.IsLetterOrDigit(last) || last is '#' or '+';
    }
}
