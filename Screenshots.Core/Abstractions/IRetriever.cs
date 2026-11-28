using Screenshots.Core.Library;

namespace Screenshots.Core.Abstractions;

/// <summary>One word of a query.</summary>
/// <param name="Word">The word after normalization.</param>
/// <param name="Stems">Its stem, or both stems when its language is unclear.</param>
/// <param name="IsBeingTyped">True for the last word of a text that has no space after it: the user may not be done typing it.</param>
/// <param name="Phrase">0 for a word outside quotes; 1, 2, ... for a word between quotes, numbered by the quoted part it is in.</param>
public sealed record QueryTerm(string Word, IReadOnlyList<string> Stems, bool IsBeingTyped, int Phrase = 0);

/// <summary>What the user asked for, as words in the order they were typed.</summary>
public sealed record ParsedQuery(IReadOnlyList<QueryTerm> Terms);

/// <summary>Which screenshots a retriever may return. The members mean the same as in <see cref="GalleryQuery"/>.</summary>
public sealed record SearchFilters(TextFilter Filter = TextFilter.All, long? FolderId = null, string? SubfolderPath = null)
{
    internal GalleryQuery ToGalleryQuery() => new(Filter, FolderId: FolderId, SubfolderPath: SubfolderPath);
}

/// <summary>A screenshot a retriever found.</summary>
/// <param name="Score">0 to 100 (a hit with score 0 is not returned).</param>
/// <param name="Kind">How it matched.</param>
/// <param name="FoundWords">How many query words it has (the k of "k of n words").</param>
/// <param name="QueryWords">How many words the query has (the n).</param>
public sealed record RetrievedHit(LibraryScreenshot Screenshot, double Score, MatchKind Kind, int FoundWords, int QueryWords);

/// <summary>A way to find screenshots for a query. <see cref="Search.SearchService"/> asks every available retriever.</summary>
public interface IRetriever
{
    /// <summary>False when something the retriever needs is missing. The app keeps working without it.</summary>
    bool IsAvailable { get; }

    /// <summary>The screenshots that match the query, in any order, each with its score.</summary>
    Task<IReadOnlyList<RetrievedHit>> RetrieveAsync(ParsedQuery query, SearchFilters filters, CancellationToken cancellationToken = default);
}
