using Screenshots.Core.Abstractions;
using Screenshots.Core.Search.Stemming;

namespace Screenshots.Core.Search;

/// <summary>
/// What the user typed as a <see cref="ParsedQuery"/>: the words and their stems from the same analyzer the index uses.
/// The last word is "being typed" when the text ends in a word character, so a space (or a closing quote) after it means it
/// is finished. The words between two quotes are one phrase (<see cref="QueryTerm.Phrase"/>); a quote that is not closed
/// runs to the end of the text, so a phrase works while it is typed.
/// </summary>
internal sealed class QueryParser
{
    private const string QuoteCharacters = "\"“”„«»";

    private readonly TextAnalyzer _analyzer;

    public QueryParser(TextAnalyzer analyzer)
    {
        _analyzer = analyzer;
    }

    public ParsedQuery Parse(string text)
    {
        var lastIsBeingTyped = EndsInWordCharacter(text);
        var terms = new List<QueryTerm>();
        var phrases = 0;
        var inQuote = false;
        foreach (var part in text.Split(QuoteCharacters.ToCharArray()))
        {
            var analyzed = _analyzer.AnalyzeQuery(part);

            // A quoted part with no word in it (the quotes of "" or "!!!") is no phrase and does not use up a number.
            var phrase = inQuote && analyzed.Words.Count > 0 ? ++phrases : 0;
            for (var i = 0; i < analyzed.Words.Count; i++)
            {
                terms.Add(new QueryTerm(
                    analyzed.Words[i],
                    analyzed.Stems[i].Split(StemmerSelector.Alternative, StringSplitOptions.RemoveEmptyEntries),
                    IsBeingTyped: false,
                    phrase));
            }

            inQuote = !inQuote;
        }

        // Only the very last word of the text can be the one being typed.
        if (lastIsBeingTyped && terms.Count > 0)
        {
            terms[^1] = terms[^1] with { IsBeingTyped = true };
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
