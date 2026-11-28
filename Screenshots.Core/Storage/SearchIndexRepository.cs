using Dapper;
using Screenshots.Core.Library;
using Screenshots.Core.Search;

namespace Screenshots.Core.Storage;

/// <summary>All SQL for the <c>search_text</c> and <c>search_fts</c> tables.</summary>
internal sealed class SearchIndexRepository
{
    private readonly Database _db;

    public SearchIndexRepository(Database db)
    {
        _db = db;
    }

    /// <summary>
    /// Makes the given words and stems the only search rows of the screenshot, in one transaction. The old row is
    /// deleted first (its trigger removes the FTS row) and then inserted, never <c>INSERT OR REPLACE</c>: SQLite does not
    /// fire the delete trigger for a replaced row, so the old FTS row would stay. With no words nothing is inserted.
    /// </summary>
    /// <param name="words">The words, separated by one space.</param>
    /// <param name="stems">One stem per word, at the same positions, separated by one space.</param>
    public Task ReplaceAsync(long imageId, string words, string stems, CancellationToken cancellationToken = default) =>
        _db.WriteAsync(
            async (connection, transaction) =>
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM search_text WHERE image_id = @imageId",
                    new { imageId },
                    transaction,
                    cancellationToken: cancellationToken));

                if (words.Length == 0)
                {
                    return;
                }

                await connection.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO search_text (image_id, words, stems) VALUES (@imageId, @words, @stems)",
                    new { imageId, words, stems },
                    transaction,
                    cancellationToken: cancellationToken));
                await connection.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO search_fts (rowid, stems) VALUES (@imageId, @stems)",
                    new { imageId, stems },
                    transaction,
                    cancellationToken: cancellationToken));
            },
            cancellationToken);

    /// <summary>
    /// The screenshots whose stems match the FTS5 expression, the best BM25 matches first, at most
    /// <paramref name="limit"/>, narrowed by the same folder, subfolder and text filter the gallery uses.
    /// </summary>
    /// <param name="match">Built by <see cref="FtsQuery"/>: every term is quoted.</param>
    /// <returns>The candidates with the stored words and stems the scorer needs.</returns>
    public async Task<IReadOnlyList<SearchCandidate>> FindCandidatesAsync(
        string match,
        GalleryQuery filter,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var (condition, filterParameters) = ImageRepository.BuildFilter(filter);
        var parameters = new DynamicParameters(filterParameters);
        parameters.Add("match", match);
        parameters.Add("limit", limit);

        using var connection = _db.OpenRead();
        var rows = await connection.QueryAsync<CandidateRow>(new CommandDefinition(
            "SELECT i.id AS Id, i.path AS Path, i.size AS Size, i.mtime AS Mtime, i.ctime AS Ctime, i.width AS Width, i.height AS Height, i.thumb_path AS ThumbPath, t.words AS Words, t.stems AS Stems " +
            "FROM search_fts " +
            "JOIN search_text t ON t.image_id = search_fts.rowid " +
            "JOIN images i ON i.id = search_fts.rowid " +
            "WHERE search_fts MATCH @match AND " + condition + " " +
            "ORDER BY search_fts.rank LIMIT @limit",
            parameters,
            cancellationToken: cancellationToken));

        return [.. rows.Select(r => new SearchCandidate(
            new ImageRow(r.Id, r.Path, r.Size, r.Mtime, r.Ctime, r.Width, r.Height, r.ThumbPath),
            r.Words,
            r.Stems))];
    }

    /// <summary>The stored words and stems of one screenshot, or null when it has no search row (not indexed yet, or no words).</summary>
    public async Task<IndexedWords?> GetAsync(long imageId, CancellationToken cancellationToken = default)
    {
        using var connection = _db.OpenRead();
        return await connection.QuerySingleOrDefaultAsync<IndexedWords>(new CommandDefinition(
            "SELECT words AS Words, stems AS Stems FROM search_text WHERE image_id = @imageId",
            new { imageId },
            cancellationToken: cancellationToken));
    }

    private sealed record CandidateRow(
        long Id,
        string Path,
        long Size,
        long Mtime,
        long? Ctime,
        long? Width,
        long? Height,
        string? ThumbPath,
        string Words,
        string Stems);
}
