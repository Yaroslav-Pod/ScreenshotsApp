using Screenshots.Core.Abstractions;

namespace Screenshots.Core.Search;

/// <summary>
/// Puts the hits of every retriever in one list: a screenshot once, with its best hit; the highest score first, then the
/// newest modified, then the highest id.
/// </summary>
internal sealed class ResultAssembler
{
    public List<RetrievedHit> Assemble(IEnumerable<IReadOnlyList<RetrievedHit>> hitsPerRetriever) =>
    [
        .. hitsPerRetriever
            .SelectMany(hits => hits)
            .GroupBy(hit => hit.Screenshot.Id)
            .Select(group => group.MaxBy(hit => hit.Score)!)
            .OrderByDescending(hit => hit.Score)
            .ThenByDescending(hit => hit.Screenshot.ModifiedAt)
            .ThenByDescending(hit => hit.Screenshot.Id),
    ];
}
