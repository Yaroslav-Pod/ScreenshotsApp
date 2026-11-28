namespace Screenshots.Core.Search;

/// <summary>The numbers that shape a search. Every search constant lives here.</summary>
/// <param name="CandidateLimit">How many screenshots the index returns for ranking, best BM25 first.</param>
/// <param name="PrefixMinLength">A word still being typed also matches longer stems from this many characters up.</param>
/// <param name="CoverageWeight">Weight of the share of query words found (C) in the score.</param>
/// <param name="PhraseWeight">Weight of the longest run of query words standing together (P).</param>
/// <param name="OrderWeight">Weight of the best chain of query words in query order (O).</param>
/// <param name="OrderMaxStep">Two words of a chain are at most this many positions apart (3 means two words may stand between).</param>
/// <param name="SameStemQuality">q of another form of the word (the same stem).</param>
/// <param name="SimilarStemQuality">q of a similar stem.</param>
/// <param name="TypedWordQuality">q of a word that starts with the query word still being typed.</param>
/// <param name="SimilarStemMinShared">Similar stems share at least this many first letters; a whole stem this long or longer is also searched as a prefix.</param>
/// <param name="StemTrimMinLength">A whole stem this long or longer is searched without its last letters (<see cref="StemTrimLength"/>).</param>
/// <param name="StemTrimLength">How many last letters of a long stem are left out of the index query.</param>
public sealed record SearchOptions(
    int CandidateLimit = 500,
    int PrefixMinLength = 3,
    double CoverageWeight = 0.60,
    double PhraseWeight = 0.25,
    double OrderWeight = 0.15,
    int OrderMaxStep = 3,
    double SameStemQuality = 0.9,
    double SimilarStemQuality = 0.7,
    double TypedWordQuality = 0.7,
    int SimilarStemMinShared = 5,
    int StemTrimMinLength = 6,
    int StemTrimLength = 2);
