using Screenshots.Core.Storage;

namespace Screenshots.Core.Library;

/// <summary>
/// The Library module's entry point: which folders are watched, and a scan that makes the
/// <c>images</c> table match the files on disk.
/// </summary>
public sealed class LibraryService
{
    private readonly ImageRepository _images;

    internal LibraryService(ImageRepository images)
    {
        _images = images;
    }

    /// <summary>Starts watching a folder. Adding a folder that is already watched does nothing.</summary>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist.</exception>
    public async Task AddFolderAsync(string path, CancellationToken cancellationToken = default)
    {
        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException(fullPath);
        }

        await _images.AddFolderAsync(fullPath, cancellationToken);
    }

    /// <summary>The watched folders, in the order they were added.</summary>
    public async Task<IReadOnlyList<LibraryFolder>> GetFoldersAsync(CancellationToken cancellationToken = default)
    {
        var rows = await _images.GetFoldersAsync(cancellationToken);
        return rows.Select(row => new LibraryFolder(row.Id, row.Path)).ToList();
    }

    /// <summary>Every screenshot the last scans found, newest first. Does not touch the disk.</summary>
    public Task<IReadOnlyList<LibraryScreenshot>> GetScreenshotsAsync(CancellationToken cancellationToken = default) =>
        GetScreenshotsAsync(GalleryQuery.Default, cancellationToken);

    /// <summary>The screenshots that match the query, in the query's order. Does not touch the disk.</summary>
    public async Task<IReadOnlyList<LibraryScreenshot>> GetScreenshotsAsync(GalleryQuery query, CancellationToken cancellationToken = default)
    {
        var rows = await _images.GetScreenshotsAsync(query, cancellationToken);
        return rows.Select(ToScreenshot).ToList();
    }

    /// <summary>One screenshot by id, or null when it is not in the library (any more).</summary>
    public async Task<LibraryScreenshot?> GetScreenshotAsync(long id, CancellationToken cancellationToken = default)
    {
        var row = await _images.GetScreenshotAsync(id, cancellationToken);
        return row is null ? null : ToScreenshot(row);
    }

    private static LibraryScreenshot ToScreenshot(ImageRow row) => new(
        row.Id,
        row.Path,
        row.Size,
        DateTimeOffset.FromUnixTimeMilliseconds(row.Mtime),
        DateTimeOffset.FromUnixTimeMilliseconds(row.Ctime ?? row.Mtime),
        (int?)row.Width,
        (int?)row.Height,
        row.ThumbPath);

    /// <summary>
    /// Walks every watched folder and reconciles it with the database by path, size and mtime.
    /// A folder that cannot be found right now (unplugged drive) is skipped, not emptied,
    /// so its screenshots are still known when it comes back.
    /// </summary>
    public async Task<ScanReport> ScanAsync(CancellationToken cancellationToken = default)
    {
        int added = 0, changed = 0, removed = 0;

        foreach (var folder in await _images.GetFoldersAsync(cancellationToken))
        {
            if (!Directory.Exists(folder.Path))
            {
                continue;
            }

            // Walking the disk blocks, so it runs off the caller's thread.
            var onDisk = await Task.Run(() => ScreenshotFileFinder.Find(folder.Path).ToList(), cancellationToken);
            var known = await _images.GetKnownImagesAsync(folder.Id, cancellationToken);

            var plan = ScanPlanner.Plan(onDisk, known);
            await _images.ApplyScanAsync(folder.Id, plan, cancellationToken);

            added += plan.Added.Count;
            changed += plan.Changed.Count;
            removed += plan.RemovedIds.Count;
        }

        return new ScanReport(added, changed, removed);
    }
}
