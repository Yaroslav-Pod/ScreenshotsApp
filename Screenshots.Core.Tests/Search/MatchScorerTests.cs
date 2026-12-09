using Screenshots.Core.Abstractions;
using Screenshots.Core.Search;

namespace Screenshots.Core.Tests.Search;

public sealed class MatchScorerTests
{
    private static readonly TextAnalyzer Analyzer = new();
    private static readonly QueryParser Parser = new(Analyzer);
    private static readonly SearchOptions Options = new();

    // The query goes through the parser and the text through the analyzer, like the real index and search do.
    private static MatchScore Score(string query, string text, SearchOptions? options = null)
    {
        var doc = Analyzer.Analyze(text);
        return MatchScorer.Score(Parser.Parse(query), doc.Words, doc.Stems, options ?? Options);
    }

    [Fact]
    public void A_partial_match_says_how_many_of_the_words_it_has()
    {
        var match = Score("visual studio c# ", "Visual Studio Installer");

        Assert.Equal(2, match.FoundWords);
        Assert.Equal(3, match.QueryWords);
    }

    [Fact]
    public void Nothing_found_scores_zero()
    {
        Assert.Equal(0.0, Score("visual studio ", "Invoice 2025").Score);
        Assert.Equal(0.0, Score("visual", "").Score);
        Assert.Equal(0.0, Score("", "Visual Studio").Score);
    }

    // ---- quoted phrases ----

    [Fact]
    public void A_missing_phrase_gives_no_result_even_when_every_free_word_is_there() =>
        Assert.Equal(0.0, Score("\"visual studio\" installer ", "Installer Visual Basic Studio").Score);

    // ---- the Ukrainian example ----

    public static TheoryData<string, double, MatchKind> UkrainianRows => new()
    {
        { "Налаштування скриншотів", 100.0, MatchKind.ExactPhrase },
        { "У налаштуваннях скриншотів", 95.0, MatchKind.PhraseOtherForms },
        { "Скриншоти: зміна налаштувань", 72.0, MatchKind.AllWords },
        { "Збережено 3 скриншоти", 45.0, MatchKind.Partial },
    };

    [Theory]
    [MemberData(nameof(UkrainianRows))]
    public void The_Ukrainian_example_scores_as_the_design_says(string text, double expected, MatchKind kind)
    {
        var match = Score("налаштування скриншотів ", text);

        Assert.InRange(match.Score, expected - 0.1, expected + 0.1);
        Assert.Equal(kind, match.Kind);
    }
}
