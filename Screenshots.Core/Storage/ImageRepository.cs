using Dapper;
using Screenshots.Core.Library;

namespace Screenshots.Core.Storage;

/// <summary>A watched folder row.</summary>
internal sealed record FolderRow(long Id, string Path);

/// <summary>
/// One <c>images</c> row as listed; <c>Mtime</c> is Unix milliseconds UTC. <c>Width</c>, <c>Height</c>
/// and <c>ThumbPath</c> are null until their stage has run.
/// </summary>
internal sealed record ImageRow(long Id, string Path, long Size, long Mtime, long? Width, long? Height, string? ThumbPath);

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
    /// Newest first. <c>mtime</c> is an integer, so it sorts as a number; the id breaks ties
    /// so two screenshots with the same time never swap places between calls.
    /// </summary>
    public async Task<IReadOnlyList<ImageRow>> GetScreenshotsAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _db.OpenRead();
        var rows = await connection.QueryAsync<ImageRow>(new CommandDefinition(
            "SELECT id AS Id, path AS Path, size AS Size, mtime AS Mtime, width AS Width, height AS Height, thumb_path AS ThumbPath FROM images ORDER BY mtime DESC, id DESC",
            cancellationToken: cancellationToken));
        return rows.AsList();
    }

    /// <summary>One listed row by id, or null when it no longer exists.</summary>
    public async Task<ImageRow?> GetScreenshotAsync(long id, CancellationToken cancellationToken = default)
    {
        using var connection = _db.OpenRead();
        return await connection.QueryFirstOrDefaultAsync<ImageRow>(new CommandDefinition(
            "SELECT id AS Id, path AS Path, size AS Size, mtime AS Mtime, width AS Width, height AS Height, thumb_path AS ThumbPath FROM images WHERE id = @id",
            new { id },
            cancellationToken: cancellationToken));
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

    /// <summary>Inserts, updates and deletes the rows of one folder in a single transaction.</summary>
    public Task ApplyScanAsync(long folderId, ScanPlan plan, CancellationToken cancellationToken = default) =>
        _db.WriteAsync(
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

                await connection.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM images WHERE id = @id",
                    plan.RemovedIds.Select(id => new { id }),
                    transaction,
                    cancellationToken: cancellationToken));
            },
            cancellationToken);
}
