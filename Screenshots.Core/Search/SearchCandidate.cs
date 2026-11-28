using Screenshots.Core.Storage;

namespace Screenshots.Core.Search;

/// <summary>A screenshot the index found for a query, with its stored words and stems (for scoring).</summary>
/// <param name="Words">The words in reading order, separated by one space.</param>
/// <param name="Stems">One stem entry per word, at the same positions, separated by one space ("a|b" for two stems).</param>
internal sealed record SearchCandidate(ImageRow Image, string Words, string Stems);

/// <summary>The words and stems stored for one screenshot, in the form of <see cref="SearchCandidate"/>.</summary>
internal sealed record IndexedWords(string Words, string Stems);
