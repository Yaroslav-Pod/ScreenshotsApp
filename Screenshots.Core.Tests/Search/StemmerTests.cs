using Screenshots.Core.Abstractions;
using Screenshots.Core.Search.Stemming;

namespace Screenshots.Core.Tests.Search;

/// <summary>The real Snowball stemmers, through <see cref="SnowballStemmer"/>. The cases are from search-design 5.3.</summary>
public sealed class StemmerTests
{
    private static readonly IStemmer Ukrainian = SnowballStemmer.Ukrainian();
    private static readonly IStemmer Russian = SnowballStemmer.Russian();
    private static readonly IStemmer English = SnowballStemmer.English();

    private static string[] Stems(IStemmer stemmer, params string[] words) => [.. words.Select(stemmer.Stem)];

    [Fact]
    public void Forms_of_screenshot_have_one_stem_and_keep_the_whole_word_stem()
    {
        Assert.Equal(["скриншот", "скриншот", "скриншот"], Stems(Ukrainian, "скриншот", "скриншоти", "скриншотів"));
    }

    [Fact]
    public void New_and_news_stay_apart()
    {
        var adjective = Stems(Ukrainian, "новий", "нового").Distinct().ToArray();
        var noun = Stems(Ukrainian, "новина", "новини").Distinct().ToArray();

        Assert.Single(adjective);
        Assert.Single(noun);
        Assert.NotEqual(adjective[0], noun[0]);
    }

    [Fact]
    public void Russian_forms_have_one_stem()
    {
        Assert.Single(Stems(Russian, "скриншот", "скриншоты", "скриншотов").Distinct());
        Assert.Single(Stems(Russian, "файл", "файлы", "файлов").Distinct());
    }

    [Fact]
    public void English_plural_and_singular_have_one_stem()
    {
        Assert.Equal(["screenshot", "screenshot"], Stems(English, "screenshots", "screenshot"));
        Assert.Single(Stems(English, "files", "file").Distinct());
    }
}
