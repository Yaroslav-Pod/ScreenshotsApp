namespace Screenshots.Core.Abstractions;

/// <summary>
/// How a screenshot matched a query, strongest first (search-design 7). Core gives the kind and the numbers; the app turns
/// them into text.
/// </summary>
public enum MatchKind
{
    /// <summary>The query words stand together, in order, each exactly as typed.</summary>
    ExactPhrase,

    /// <summary>The query words stand together, in order, some in another form.</summary>
    PhraseOtherForms,

    /// <summary>Every query word is there, in query order, with at most two other words between neighbours.</summary>
    AllWordsInOrder,

    /// <summary>Every query word is there.</summary>
    AllWords,

    /// <summary>Only some of the query words are there (<c>k of n</c>).</summary>
    Partial,

    /// <summary>A one-word query found the same word.</summary>
    ExactWord,

    /// <summary>A one-word query found another form of the word.</summary>
    OtherForm,

    /// <summary>A one-word query found a similar word (a similar stem, or a word that starts with what is being typed).</summary>
    SimilarWord,
}
