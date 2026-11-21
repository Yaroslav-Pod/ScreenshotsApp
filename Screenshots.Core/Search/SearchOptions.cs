namespace Screenshots.Core.Search;

/// <summary>The numbers that shape a search. Every search constant lives here.</summary>
/// <param name="CandidateLimit">How many screenshots the index returns for ranking, best BM25 first.</param>
/// <param name="PrefixMinLength">A query word of this many characters or more also matches words that start with it.</param>
public sealed record SearchOptions(int CandidateLimit = 500, int PrefixMinLength = 3);
