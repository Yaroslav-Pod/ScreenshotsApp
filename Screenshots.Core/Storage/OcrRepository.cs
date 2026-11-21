using Dapper;
using Screenshots.Core.Abstractions;
using Screenshots.Core.Stages;

namespace Screenshots.Core.Storage;

/// <summary>All SQL for the <c>ocr_lines</c> table.</summary>
internal sealed class OcrRepository
{
    private readonly Database _db;

    public OcrRepository(Database db)
    {
        _db = db;
    }

    /// <summary>
    /// Makes <paramref name="lines"/> the only lines of the screenshot. The old lines are deleted and the new
    /// ones inserted in one transaction, so a reader or a crash never sees half of each. In the same transaction the
    /// screenshot's search stage row is removed: what was derived from the old lines is stale, and a missing row makes the
    /// queue run that stage again.
    /// </summary>
    /// <param name="engine">Engine name and version, stored with every line.</param>
    public Task ReplaceLinesAsync(
        long imageId,
        string engine,
        IReadOnlyList<OcrLine> lines,
        CancellationToken cancellationToken = default) =>
        _db.WriteAsync(
            async (connection, transaction) =>
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM ocr_lines WHERE image_id = @imageId",
                    new { imageId },
                    transaction,
                    cancellationToken: cancellationToken));
                await connection.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM image_stage WHERE image_id = @imageId AND stage = @searchStage",
                    new { imageId, searchStage = SearchIndexStage.StageName },
                    transaction,
                    cancellationToken: cancellationToken));

                if (lines.Count == 0)
                {
                    return;
                }

                var rows = lines.Select((line, index) => new
                {
                    imageId,
                    lineNo = index,
                    text = line.Text,
                    x = line.Box.X,
                    y = line.Box.Y,
                    w = line.Box.Width,
                    h = line.Box.Height,
                    score = line.Score,
                    engine,
                });
                await connection.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO ocr_lines (image_id, line_no, text, x, y, w, h, score, engine) VALUES (@imageId, @lineNo, @text, @x, @y, @w, @h, @score, @engine)",
                    rows,
                    transaction,
                    cancellationToken: cancellationToken));
            },
            cancellationToken);

    /// <summary>The lines of one screenshot in reading order; empty when none were read.</summary>
    public async Task<IReadOnlyList<OcrLine>> GetLinesAsync(long imageId, CancellationToken cancellationToken = default)
    {
        using var connection = _db.OpenRead();
        var rows = await connection.QueryAsync<Row>(new CommandDefinition(
            "SELECT text AS Text, x AS X, y AS Y, w AS W, h AS H, score AS Score FROM ocr_lines WHERE image_id = @imageId ORDER BY line_no",
            new { imageId },
            cancellationToken: cancellationToken));

        return [.. rows.Select(r => new OcrLine(r.Text, new PixelRect((int)r.X, (int)r.Y, (int)r.W, (int)r.H), (float)r.Score))];
    }

    // SQLite integers and reals arrive as long and double.
    private sealed record Row(string Text, long X, long Y, long W, long H, double Score);
}
