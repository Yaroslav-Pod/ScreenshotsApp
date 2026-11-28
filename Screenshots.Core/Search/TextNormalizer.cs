using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Screenshots.Core.Search;

/// <summary>Normalized text, and for each of its chars where it came from in the original: <c>[Starts[i], Ends[i])</c>.</summary>
internal sealed record NormalizedText(string Text, IReadOnlyList<int> Starts, IReadOnlyList<int> Ends);

/// <summary>A word of normalized text: the word (look-alike letters fixed) and its place in that text.</summary>
internal readonly record struct WordPosition(string Word, int Start, int Length);

/// <summary>
/// The one text normalization used by indexing and by the query. If the two sides normalized differently,
/// a word could be stored one way and searched another way and never match, so both call exactly this code.
/// </summary>
internal static partial class TextNormalizer
{
    /// <summary>The apostrophe the index stores. FTS5's tokenizer treats it as a letter, so a word with it stays whole.</summary>
    public const char IndexApostrophe = 'ʼ';

    // Letters and digits, optionally joined by the apostrophe ("м'ясо", "don't"), optionally ending in # or ++
    // ("c#", "c++", "f#"). Everything else separates words.
    [GeneratedRegex(@"[\p{L}\p{N}]+(?:ʼ\p{L}+)*(?:#|\+\+)?")]
    private static partial Regex WordPattern();

    // Letters that look the same in Latin and Cyrillic; OCR mixes them up. The two strings line up by position.
    private const string LatinLookAlikes = "aceiopxykmhtbj";
    private const string CyrillicLookAlikes = "асеіорхукмнтвј";

    /// <summary>NFKC, lower case, one apostrophe between letters, and ё as е.</summary>
    public static string Normalize(string text) => NormalizeWithMap(text).Text;

    /// <summary>
    /// <see cref="Normalize"/>, and for every char of the result the place in <paramref name="text"/> it came from. The text
    /// is normalized one text element at a time (a letter with its accents, a surrogate pair), so a char of the result maps
    /// to a whole element: "ﬁ" gives "f" and "i" that both map to the one original char. This is the only normalization
    /// code, so the index and the marking of found words cannot disagree.
    /// </summary>
    public static NormalizedText NormalizeWithMap(string text)
    {
        var lower = new StringBuilder(text.Length);
        var starts = new List<int>(text.Length);
        var ends = new List<int>(text.Length);

        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            var start = elements.ElementIndex;
            var end = start + ((string)elements.Current).Length;
            var normalized = ((string)elements.Current).Normalize(NormalizationForm.FormKC).ToLowerInvariant();
            lower.Append(normalized);
            for (var i = 0; i < normalized.Length; i++)
            {
                starts.Add(start);
                ends.Add(end);
            }
        }

        // Same length: a char is replaced by a char, so the map stays as it is.
        for (var i = 0; i < lower.Length; i++)
        {
            var c = lower[i];
            if (IsApostrophe(c) && i > 0 && i + 1 < lower.Length && char.IsLetter(lower[i - 1]) && char.IsLetter(lower[i + 1]))
            {
                lower[i] = IndexApostrophe;
            }
            else if (c == 'ё')
            {
                lower[i] = 'е';
            }
        }

        return new NormalizedText(lower.ToString(), starts, ends);
    }

    /// <summary>The words of already normalized text, in reading order, each with its look-alike letters fixed.</summary>
    public static IReadOnlyList<string> Split(string normalizedText) =>
        [.. SplitWithPositions(normalizedText).Select(word => word.Word)];

    /// <summary>
    /// <see cref="Split"/> with where each word is in <paramref name="normalizedText"/>. Fixing look-alike letters never
    /// changes the length, so the place is the word's place in the text, not in a changed copy.
    /// </summary>
    public static IReadOnlyList<WordPosition> SplitWithPositions(string normalizedText)
    {
        var words = new List<WordPosition>();
        foreach (Match match in WordPattern().Matches(normalizedText))
        {
            words.Add(new WordPosition(FixMixedScript(match.Value), match.Index, match.Length));
        }

        return words;
    }

    /// <summary>
    /// "Vіsual" with a Cyrillic "і" is OCR noise: look-alike letters become the script most of the word is written in
    /// (a tie goes to Latin). A word in one script, or with no letters of either, is returned as it is.
    /// </summary>
    public static string FixMixedScript(string word)
    {
        var latin = 0;
        var cyrillic = 0;
        foreach (var c in word)
        {
            if (c is >= 'a' and <= 'z')
            {
                latin++;
            }
            else if (c is >= 'Ѐ' and <= 'ӿ')
            {
                cyrillic++;
            }
        }

        if (latin == 0 || cyrillic == 0)
        {
            return word;
        }

        var (from, to) = latin >= cyrillic ? (CyrillicLookAlikes, LatinLookAlikes) : (LatinLookAlikes, CyrillicLookAlikes);
        var chars = word.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            var at = from.IndexOf(chars[i], StringComparison.Ordinal);
            if (at >= 0)
            {
                chars[i] = to[at];
            }
        }

        return new string(chars);
    }

    private static bool IsApostrophe(char c) => c is '\'' or '’' or 'ʼ' or '`' or '‘' or '′';
}
