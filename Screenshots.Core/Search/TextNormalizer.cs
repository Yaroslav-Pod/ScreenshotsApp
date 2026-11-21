using System.Text;
using System.Text.RegularExpressions;

namespace Screenshots.Core.Search;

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
    public static string Normalize(string text)
    {
        var lower = text.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var result = new StringBuilder(lower.Length);

        for (var i = 0; i < lower.Length; i++)
        {
            var c = lower[i];
            if (IsApostrophe(c) && i > 0 && i + 1 < lower.Length && char.IsLetter(lower[i - 1]) && char.IsLetter(lower[i + 1]))
            {
                c = IndexApostrophe;
            }
            else if (c == 'ё')
            {
                c = 'е';
            }

            result.Append(c);
        }

        return result.ToString();
    }

    /// <summary>The words of already normalized text, in reading order, each with its look-alike letters fixed.</summary>
    public static IReadOnlyList<string> Split(string normalizedText)
    {
        var words = new List<string>();
        foreach (Match match in WordPattern().Matches(normalizedText))
        {
            words.Add(FixMixedScript(match.Value));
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
