namespace Screenshots.Core.Search;

/// <summary>A word of the screenshot in reading order and where it stands in the original text of its line.</summary>
/// <param name="Word">The word as the index stores it.</param>
/// <param name="Line">The index of the line, in the order of the OCR lines.</param>
/// <param name="Start">Where the word starts in the line's original text.</param>
/// <param name="Length">How many chars of the original text the word covers.</param>
internal readonly record struct LocatedWord(string Word, int Line, int Start, int Length);

/// <summary>
/// Finds the words of the OCR lines in the original text. The index is made from normalized text, which can be longer or
/// shorter than the original ("ﬁ" is two letters, "…" three dots), so the word's place is mapped back through
/// <see cref="TextNormalizer.NormalizeWithMap"/>. The words come out in the order the index stores them, so word number
/// i here is word number i of the index.
/// </summary>
internal static class WordLocator
{
    public static IReadOnlyList<LocatedWord> Locate(IReadOnlyList<string> lineTexts)
    {
        var located = new List<LocatedWord>();
        for (var line = 0; line < lineTexts.Count; line++)
        {
            var normalized = TextNormalizer.NormalizeWithMap(lineTexts[line]);
            foreach (var word in TextNormalizer.SplitWithPositions(normalized.Text))
            {
                var start = normalized.Starts[word.Start];
                var end = normalized.Ends[word.Start + word.Length - 1];
                located.Add(new LocatedWord(word.Word, line, start, end - start));
            }
        }

        return located;
    }
}
