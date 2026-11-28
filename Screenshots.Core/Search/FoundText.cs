namespace Screenshots.Core.Search;

/// <summary>A stretch of a text: <paramref name="Length"/> chars from <paramref name="Start"/>.</summary>
public readonly record struct CharRange(int Start, int Length);

/// <summary>
/// The recognized text of one screenshot and the words of a search that were found in it, for marking them.
/// </summary>
/// <param name="Text">The OCR lines joined with one line break ("\n"), as they are shown.</param>
/// <param name="Ranges">The found words as places in <paramref name="Text"/>, in reading order, one per word.</param>
/// <param name="Lines">The numbers of the lines that have a found word, in the order of the OCR lines (the same numbers as in the screenshot's detail).</param>
public sealed record FoundText(string Text, IReadOnlyList<CharRange> Ranges, IReadOnlyList<int> Lines)
{
    /// <param name="lineTexts">The original text of every line.</param>
    /// <param name="words">The words of the screenshot, from <see cref="WordLocator"/> for the same lines.</param>
    /// <param name="positions">The numbers of the found words in <paramref name="words"/>, in any order.</param>
    internal static FoundText Build(IReadOnlyList<string> lineTexts, IReadOnlyList<LocatedWord> words, IReadOnlyList<int> positions)
    {
        var lineStarts = new int[lineTexts.Count];
        var offset = 0;
        for (var line = 0; line < lineTexts.Count; line++)
        {
            lineStarts[line] = offset;
            offset += lineTexts[line].Length + 1;
        }

        var ranges = new List<CharRange>();
        var lines = new SortedSet<int>();
        foreach (var position in positions.Distinct().Order())
        {
            var word = words[position];
            ranges.Add(new CharRange(lineStarts[word.Line] + word.Start, word.Length));
            lines.Add(word.Line);
        }

        return new FoundText(string.Join('\n', lineTexts), ranges, [.. lines]);
    }
}
