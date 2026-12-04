using Dapper;
using Screenshots.Core.Library;
using Screenshots.Core.Pipeline;
using Screenshots.Core.Stages;

namespace Screenshots.Core.Storage;

/// <summary>A watched folder row.</summary>
internal sealed record FolderRow(long Id, string Path);

/// <summary>
/// One <c>images</c> row as listed; <c>Mtime</c> and <c>Ctime</c> are Unix milliseconds UTC. <c>Ctime</c>,
/// <c>Width</c>, <c>Height</c> and <c>ThumbPath</c> are null until their stage has run.
/// </summary>
internal sealed record ImageRow(long Id, string Path, long Size, long Mtime, long? Ctime, long? Width, long? Height, string? ThumbPath);

/// <summary>The folder a screenshot belongs to and its full path.</summary>
internal sealed record ImagePathRow(long FolderId, string Path);

/// <summary>All SQL for the <c>folders</c> and <c>images</c> tables.</summary>
internal sealed class ImageRepository
{
    private readonly Database _db;

    public ImageRepository(Database db)
    {
        _db = db;
    }

    /// <summary>Adds the folder unless it is already there.</summary>
    public Task AddFolderAsync(string path, CancellationToken cancellationToken = default) =>
        _db.WriteAsync(
            (connection, transaction) => connection.ExecuteAsync(new CommandDefinition(
                "INSERT OR IGNORE INTO folders (path, added_at) VALUES (@path, @addedAt)",
                new { path, addedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() },
                transaction,
                cancellationToken: cancellationToken)),
            cancellationToken);

    public async Task<IReadOnlyList<FolderRow>> GetFoldersAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _db.OpenRead();
        var rows = await connection.QueryAsync<FolderRow>(new CommandDefinition(
            "SELECT id, path FROM folders ORDER BY id",
            cancellationToken: cancellationToken));
        return rows.AsList();
    }

    /// <summary>
    /// Removes the folder. The database cascades the rest: its images, and from them the queue rows, text lines and
    /// search text (a trigger removes the search index row). Nothing on disk is touched.
    /// </summary>
    public Task DeleteFolderAsync(long folderId, CancellationToken cancellationToken = default) =>
        _db.WriteAsync(
            (connection, transaction) => connection.ExecuteAsync(new CommandDefinition(
                "DELETE FROM folders WHERE id = @folderId",
                new { folderId },
                transaction,
                cancellationToken: cancellationToken)),
            cancellationToken);

    /// <summary>The folder and path of every screenshot; the albums' counts and subfolder trees are derived from it.</summary>
    public async Task<IReadOnlyList<ImagePathRow>> GetImagePathsAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _db.OpenRead();
        var rows = await connection.QueryAsync<ImagePathRow>(new CommandDefinition(
            "SELECT folder_id AS FolderId, path AS Path FROM images",
            cancellationToken: cancellationToken));
        return rows.AsList();
    }

    // The text filters as SQL conditions on the alias "i". They are fixed strings picked by the enum, so no
    // caller text reaches the SQL; the values come in as parameters. They match how the detail service
    // decides a screenshot's text state, so a tile found by a filter shows the same state on its detail page.
    private const string HasLines = "EXISTS (SELECT 1 FROM ocr_lines l WHERE l.image_id = i.id)";

    private const string ReadWithoutText =
        "NOT EXISTS (SELECT 1 FROM ocr_lines l WHERE l.image_id = i.id) " +
        "AND EXISTS (SELECT 1 FROM image_stage s WHERE s.image_id = i.id AND s.stage = @ocrStage AND s.status = @done)";

    // Shared with StageRepository, so the Settings count of screenshots with errors and this filter are one rule.
    internal const string AttemptsUsedUp =
        "EXISTS (SELECT 1 FROM image_stage s WHERE s.image_id = i.id AND s.status = @failed AND s.attempts >= @maxAttempts)";

    // The sort keys as SQL on the alias "i", picked by the enum like the filters above. Every integer key sorts as a
    // number. The aspect ratio puts a screenshot whose size is not known (or has no height) after all others: the
    // first term is 0 for a known size and 1 for an unknown one, and it always sorts ascending, whatever the direction.
    private const string UnknownShape = "(i.width IS NULL OR i.height IS NULL OR i.height = 0)";

    /// <summary>
    /// The screenshots that match the query, in its order. The database orders by the chosen key (modified time,
    /// creation time or size; the creation time falls back to the modified time while it is not read yet; the
    /// aspect ratio is width divided by height with unknown sizes last), and the id breaks ties in the same direction
    /// so equal keys never swap places between calls. A name sort orders here, by file name ignoring case, again
    /// with the id as the tie-break.
    /// </summary>
    public async Task<IReadOnlyList<ImageRow>> GetScreenshotsAsync(GalleryQuery query, CancellationToken cancellationToken = default)
    {
        var (filter, filterParameters) = BuildFilter(query);

        var direction = query.Direction == SortDirection.Ascending ? "ASC" : "DESC";
        var orderBy = query.Sort switch
        {
            GallerySort.Created => $"COALESCE(i.ctime, i.mtime) {direction}, i.id {direction}",
            GallerySort.Size => $"i.size {direction}, i.id {direction}",
            GallerySort.AspectRatio =>
                $"{UnknownShape} ASC, CASE WHEN {UnknownShape} THEN 0 ELSE CAST(i.width AS REAL) / i.height END {direction}, i.id {direction}",
            _ => $"i.mtime {direction}, i.id {direction}",
        };

        var sql =
            "SELECT i.id AS Id, i.path AS Path, i.size AS Size, i.mtime AS Mtime, i.ctime AS Ctime, i.width AS Width, i.height AS Height, i.thumb_path AS ThumbPath " +
            "FROM images i " +
            "WHERE " + filter + " " +
            "ORDER BY " + orderBy;

        using var connection = _db.OpenRead();
        var rows = (await connection.QueryAsync<ImageRow>(new CommandDefinition(
            sql,
            filterParameters,
            cancellationToken: cancellationToken))).AsList();

        if (query.Sort == GallerySort.Name)
        {
            var byName = rows.OrderBy(row => Path.GetFileName(row.Path), StringComparer.CurrentCultureIgnoreCase);
            rows = (query.Direction == SortDirection.Ascending
                ? byName.ThenBy(row => row.Id)
                : rows.OrderByDescending(row => Path.GetFileName(row.Path), StringComparer.CurrentCultureIgnoreCase).ThenByDescending(row => row.Id))
                .ToList();
        }

        return rows;
    }

    /// <summary>
    /// The condition and parameters that say which screenshots a <see cref="GalleryQuery"/> means (folder, subfolder and
    /// text filter, on the alias "i"). The gallery list and the search candidates both use it, so the meaning is written once.
    /// The condition is built from fixed strings; every value is a parameter.
    /// </summary>
    internal static (string Condition, object Parameters) BuildFilter(GalleryQuery query)
    {
        var textCondition = query.Text switch
        {
            TextFilter.WithText => HasLines,
            TextFilter.WithoutText => ReadWithoutText,
            TextFilter.WithErrors => AttemptsUsedUp,
            _ => "1 = 1",
        };

        // A subfolder is "the path starts with this text". substr compares literally (LIKE would treat % and _ in a
        // folder name as wildcards) and counts characters as Unicode code points, so the length is counted the same way.
        var subfolderPrefix = query.SubfolderPath is null ? null : FolderPaths.PrefixOf(query.SubfolderPath);
        var subfolderLength = subfolderPrefix?.EnumerateRunes().Count() ?? 0;

        var condition =
            "(@folderId IS NULL OR i.folder_id = @folderId) " +
            "AND (@subfolderPrefix IS NULL OR substr(i.path, 1, @subfolderLength) = @subfolderPrefix) AND " + textCondition;
        var parameters = new
        {
            folderId = query.FolderId,
            subfolderPrefix,
            subfolderLength,
            ocrStage = OcrStage.StageName,
            done = (int)StageState.Done,
            failed = (int)StageState.Failed,
            maxAttempts = StageRunner.MaxAttempts,
        };
        return (condition, parameters);
    }

    /// <summary>One listed row by id, or null when it no longer exists.</summary>
    public async Task<ImageRow?> GetScreenshotAsync(long id, CancellationToken cancellationToken = default)
    {
        using var connection = _db.OpenRead();
        return await connection.QueryFirstOrDefaultAsync<ImageRow>(new CommandDefinition(
            "SELECT id AS Id, path AS Path, size AS Size, mtime AS Mtime, ctime AS Ctime, width AS Width, height AS Height, thumb_path AS ThumbPath FROM images WHERE id = @id",
            new { id },
            cancellationToken: cancellationToken));
    }

    /// <summary>
    /// The ids from <paramref name="ids"/> that have a row. The list travels as one JSON array and is unpacked by
    /// <c>json_each</c>, so its length is not limited by SQLite's parameter count.
    /// </summary>
    public async Task<IReadOnlyList<long>> GetExistingIdsAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        using var connection = _db.OpenRead();
        var rows = await connection.QueryAsync<long>(new CommandDefinition(
            "SELECT id FROM images WHERE id IN (SELECT value FROM json_each(@ids))",
            new { ids = System.Text.Json.JsonSerializer.Serialize(ids) },
            cancellationToken: cancellationToken));
        return rows.AsList();
    }

    /// <summary>Stores the pixel size the metadata stage read from the file.</summary>
    public Task SaveDimensionsAsync(long imageId, int width, int height, CancellationToken cancellationToken = default) =>
        _db.WriteAsync(
            (connection, transaction) => connection.ExecuteAsync(new CommandDefinition(
                "UPDATE images SET width = @width, height = @height WHERE id = @imageId",
                new { imageId, width, height },
                transaction,
                cancellationToken: cancellationToken)),
            cancellationToken);

    /// <summary>Stores the file creation time (Unix milliseconds UTC) the metadata stage read.</summary>
    public Task SaveCtimeAsync(long imageId, long ctimeUnixMs, CancellationToken cancellationToken = default) =>
        _db.WriteAsync(
            (connection, transaction) => connection.ExecuteAsync(new CommandDefinition(
                "UPDATE images SET ctime = @ctimeUnixMs WHERE id = @imageId",
                new { imageId, ctimeUnixMs },
                transaction,
                cancellationToken: cancellationToken)),
            cancellationToken);

    /// <summary>Stores where the thumbnail stage wrote the thumbnail file.</summary>
    public Task SaveThumbnailPathAsync(long imageId, string thumbnailPath, CancellationToken cancellationToken = default) =>
        _db.WriteAsync(
            (connection, transaction) => connection.ExecuteAsync(new CommandDefinition(
                "UPDATE images SET thumb_path = @thumbnailPath WHERE id = @imageId",
                new { imageId, thumbnailPath },
                transaction,
                cancellationToken: cancellationToken)),
            cancellationToken);

    public async Task<IReadOnlyList<KnownImage>> GetKnownImagesAsync(long folderId, CancellationToken cancellationToken = default)
    {
        using var connection = _db.OpenRead();
        var rows = await connection.QueryAsync<KnownImage>(new CommandDefinition(
            "SELECT id, path, size, mtime FROM images WHERE folder_id = @folderId",
            new { folderId },
            cancellationToken: cancellationToken));
        return rows.AsList();
    }

    /// <summary>
    /// Inserts, updates and deletes the rows of one folder in a single transaction. Every screenshot of the folder that
    /// is left and whose queue rows say its file was missing goes back to Pending: the scan has just seen the file.
    /// Returns how many screenshots that was, also when the plan itself is empty.
    /// </summary>
    public async Task<int> ApplyScanAsync(long folderId, ScanPlan plan, CancellationToken cancellationToken = default)
    {
        var requeued = 0;
        await _db.WriteAsync(
            async (connection, transaction) =>
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO images (folder_id, path, size, mtime) VALUES (@folderId, @Path, @Size, @MtimeUnixMs)",
                    plan.Added.Select(f => new { folderId, f.Path, f.Size, f.MtimeUnixMs }),
                    transaction,
                    cancellationToken: cancellationToken));

                await connection.ExecuteAsync(new CommandDefinition(
                    "UPDATE images SET size = @Size, mtime = @MtimeUnixMs WHERE id = @Id",
                    plan.Changed.Select(c => new { c.Id, c.File.Size, c.File.MtimeUnixMs }),
                    transaction,
                    cancellationToken: cancellationToken));

                // The file is different now, so every stage has to look at it again.
                await connection.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM image_stage WHERE image_id = @Id",
                    plan.Changed.Select(c => new { c.Id }),
                    transaction,
                    cancellationToken: cancellationToken));

                // What was read from the old file must not stay searchable while the new one waits for its stages
                // (or for the OCR model): the recognized lines and the search text go too, and the trigger on
                // search_text removes the search index row.
                await connection.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM ocr_lines WHERE image_id = @Id",
                    plan.Changed.Select(c => new { c.Id }),
                    transaction,
                    cancellationToken: cancellationToken));
                await connection.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM search_text WHERE image_id = @Id",
                    plan.Changed.Select(c => new { c.Id }),
                    transaction,
                    cancellationToken: cancellationToken));

                await connection.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM images WHERE id = @id",
                    plan.RemovedIds.Select(id => new { id }),
                    transaction,
                    cancellationToken: cancellationToken));

                // After the removals, so only screenshots whose file the scan found are put back.
                var parameters = new
                {
                    folderId,
                    missing = (int)StageState.Missing,
                    pending = (int)StageState.Pending,
                    now = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                };
                requeued = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                    """
                    SELECT COUNT(DISTINCT image_id) FROM image_stage
                    WHERE status = @missing AND image_id IN (SELECT id FROM images WHERE folder_id = @folderId)
                    """,
                    parameters,
                    transaction,
                    cancellationToken: cancellationToken));
                await connection.ExecuteAsync(new CommandDefinition(
                    """
                    UPDATE image_stage SET status = @pending, updated_at = @now
                    WHERE status = @missing AND image_id IN (SELECT id FROM images WHERE folder_id = @folderId)
                    """,
                    parameters,
                    transaction,
                    cancellationToken: cancellationToken));
            },
            cancellationToken);
        return requeued;
    }
}
