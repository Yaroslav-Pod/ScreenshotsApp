using Screenshots.Core.Search;

namespace Screenshots.Core.Tests.Search;

public sealed class TextNormalizerTests
{
    [Theory]
    [InlineData("ﬁle", "file")]
    [InlineData("ＡＢＣ １２", "abc 12")]
    [InlineData("Visual STUDIO", "visual studio")]
    [InlineData("Привіт", "привіт")]
    [InlineData("ещё", "еще")]
    [InlineData("Ёж", "еж")]
    public void Normalize_applies_nfkc_lower_case_and_yo(string input, string expected) =>
        Assert.Equal(expected, TextNormalizer.Normalize(input));
}
