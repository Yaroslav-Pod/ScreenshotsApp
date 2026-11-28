using System;
using System.Globalization;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.Core.Abstractions;
using Screenshots.Core.Search;

namespace Screenshots.App.ViewModels;

/// <summary>
/// The text of a search result's badge, "87% · All words". Core says how a screenshot matched (<see cref="MatchKind"/> and
/// the numbers); the words come from the resources, which are read once on the UI thread, as <see cref="FileSizeFormats"/> does.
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
    string Badge)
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
        strings.GetString("MatchBadgeFormat"));

    /// <summary>The badge text: the score rounded to a whole percent, a dot, and the label of the kind of match.</summary>
    public string Format(SearchResultItem item)
    {
        var percent = (int)Math.Round(item.Score, MidpointRounding.AwayFromZero);
        return string.Format(CultureInfo.CurrentCulture, Badge, percent, LabelOf(item));
    }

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
