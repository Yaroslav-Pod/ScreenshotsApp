using Dapper;
using Screenshots.Core.Library;

namespace Screenshots.Core.Storage;

/// <summary>A watched folder row.</summary>
internal sealed record FolderRow(long Id, string Path);

/// <summary>One <c>images</c> row as listed; <c>Mtime</c> is Unix milliseconds UTC.</summary>
internal sealed record ImageRow(long Id, string Path, long Size, long Mtime);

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
            "SELECT id AS Id, path AS Path, size AS Size, mtime AS Mtime FROM images ORDER BY mtime DESC, id DESC",
            cancellationToken: cancellationToken));
        return rows.AsList();
    }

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

                await connection.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM images WHERE id = @id",
                    plan.RemovedIds.Select(id => new { id }),
                    transaction,
                    cancellationToken: cancellationToken));
            },
            cancellationToken);
}
