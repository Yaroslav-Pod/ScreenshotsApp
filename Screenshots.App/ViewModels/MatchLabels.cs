using System;
using System.Globalization;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.Core.Abstractions;
using Screenshots.Core.Search;

namespace Screenshots.App.ViewModels;

/// <summary>
/// The words of a search result: its group name ("All words", "2 of 3 words") and its percent ("87%"). Core says how a
/// screenshot matched (<see cref="MatchKind"/> and the numbers); the words come from the resources, which are read once on the
/// UI thread, as <see cref="FileSizeFormats"/> does.
/// </summary>
public sealed record MatchLabels(
    string ExactPhrase,
    string PhraseOtherForms,
    string AllWordsInOrder,
    string AllWords,
    string Partial,
    string ExactWord,
    string OtherForm,
    string SimilarWord,
    string Percent)
{
    public static MatchLabels Load(ResourceLoader strings) => new(
        strings.GetString("MatchKindExactPhrase"),
        strings.GetString("MatchKindPhraseOtherForms"),
        strings.GetString("MatchKindAllWordsInOrder"),
        strings.GetString("MatchKindAllWords"),
        strings.GetString("MatchKindPartial"),
        strings.GetString("MatchKindExactWord"),
        strings.GetString("MatchKindOtherForm"),
        strings.GetString("MatchKindSimilarWord"),
        strings.GetString("MatchPercentFormat"));

    /// <summary>The score rounded to a whole percent, as the tile's badge and the info panel show it ("87%").</summary>
    public string FormatPercent(SearchResultItem item) =>
        string.Format(CultureInfo.CurrentCulture, Percent, (int)Math.Round(item.Score, MidpointRounding.AwayFromZero));

    /// <summary>The name of the group the result belongs to ("All words", "2 of 3 words").</summary>
    public string Label(SearchResultItem item) => LabelOf(item);

    private string LabelOf(SearchResultItem item) => item.Kind switch
    {
        MatchKind.ExactPhrase => ExactPhrase,
        MatchKind.PhraseOtherForms => PhraseOtherForms,
        MatchKind.AllWordsInOrder => AllWordsInOrder,
        MatchKind.AllWords => AllWords,
        MatchKind.ExactWord => ExactWord,
        MatchKind.OtherForm => OtherForm,
        MatchKind.SimilarWord => SimilarWord,
        _ => string.Format(CultureInfo.CurrentCulture, Partial, item.FoundWords, item.QueryWords),
    };
}
