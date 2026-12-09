using Screenshots.Core.Search;

namespace Screenshots.Core.Tests.Search;

public sealed class QueryParserTests
{
    private static readonly QueryParser Parser = new(new TextAnalyzer());

    // ---- quotes ----

    private static string Phrases(string text) =>
        string.Join('|', Parser.Parse(text).Terms.Select(t => $"{t.Word}:{t.Phrase}"));

    [Fact]
    public void The_words_between_two_quotes_are_one_phrase() =>
        Assert.Equal("new:0|visual:1|studio:1|code:0", Phrases("new \"visual studio\" code "));
}
