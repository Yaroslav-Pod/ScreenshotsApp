using Screenshots.Core.Storage;

namespace Screenshots.Core.Library;

/// <summary>
/// The Library module's entry point: which folders are watched, and a scan that makes the
/// <c>images</c> table match the files on disk.
/// </summary>
public sealed class LibraryService
{
    private readonly ImageRepository _images;

    // One scan at a time: a second request waits for the first and then plans from the rows the first wrote.
    private readonly SemaphoreSlim _scanGate = new(1, 1);

    internal LibraryService(ImageRepository images)
    {
        _images = images;
    }

    /// <summary>
    /// Starts watching a folder. Adding a folder that is already watched (letter case and a trailing separator
    /// do not matter) does nothing.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist.</exception>
    /// <exception cref="FolderOverlapException">The folder lies inside a watched album or contains one.</exception>
    public async Task AddFolderAsync(string path, CancellationToken cancellationToken = default)
    {
        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException(fullPath);
        }

        // Windows compares paths ignoring case, so the albums do too. The check and the insert are two steps;
        // the UI runs one add at a time.
        var requestedPrefix = FolderPaths.PrefixOf(fullPath);
        foreach (var existing in await _images.GetFoldersAsync(cancellationToken))
        {
            var existingPrefix = FolderPaths.PrefixOf(existing.Path);
            if (string.Equals(requestedPrefix, existingPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (requestedPrefix.StartsWith(existingPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new FolderOverlapException(fullPath, existing.Path, FolderOverlap.Inside);
            }

            if (existingPrefix.StartsWith(requestedPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new FolderOverlapException(fullPath, existing.Path, FolderOverlap.Contains);
            }
        }

        await _images.AddFolderAsync(fullPath, cancellationToken);
        RaiseFoldersChanged();
    }

    /// <summary>
    /// Raised after a folder was added or removed, on the thread that did it. The folder watcher uses it to start
    /// and stop watching; a handler must not block and must not throw.
    /// </summary>
    internal event EventHandler? FoldersChanged;

    private void RaiseFoldersChanged()
    {
        try
        {
            FoldersChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception)
        {
            // A listener's failure must not turn a successful add or remove into an error for the caller.
        }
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

    /// <summary>
    /// Which of these screenshot ids are still in the library, in one read. For a page that holds a list of ids and wants
    /// to drop the ones a scan removed. Does not touch the disk.
    /// </summary>
    public async Task<IReadOnlySet<long>> GetExistingIdsAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default)
    {
        var found = await _images.GetExistingIdsAsync(ids, cancellationToken);
        return found.ToHashSet();
    }

    internal static LibraryScreenshot ToScreenshot(ImageRow row) => new(
        row.Id,
        row.Path,
        row.Size,
        DateTimeOffset.FromUnixTimeMilliseconds(row.Mtime),
        DateTimeOffset.FromUnixTimeMilliseconds(row.Ctime ?? row.Mtime),
        (int?)row.Width,
        (int?)row.Height,
        row.ThumbPath);

    /// <summary>
    /// Stops watching the folder and forgets everything stored about it: its screenshots, their work queue rows,
    /// recognized text and search text. Files on disk are never touched, and thumbnail files stay (a cache).
    /// An unknown id does nothing. The caller must stop the background work first, because a screenshot that
    /// disappears while a stage runs on it makes that stage's write fail.
    /// </summary>
    public async Task RemoveFolderAsync(long folderId, CancellationToken cancellationToken = default)
    {
        // Waits for a running scan, so a scan never writes rows for a folder that is deleted under it.
        await _scanGate.WaitAsync(cancellationToken);
        try
        {
            await _images.DeleteFolderAsync(folderId, cancellationToken);
        }
        finally
        {
            _scanGate.Release();
        }

        RaiseFoldersChanged();
    }

    /// <summary>
    /// The watched folders in the order they were added, each with its screenshot count and the tree of folders
    /// below it. Does not touch the disk: the counts are those of the last scan.
    /// </summary>
    public async Task<IReadOnlyList<LibraryAlbum>> GetAlbumsAsync(CancellationToken cancellationToken = default)
    {
        var folders = await _images.GetFoldersAsync(cancellationToken);
        var pathsByFolder = (await _images.GetImagePathsAsync(cancellationToken)).ToLookup(row => row.FolderId, row => row.Path);

        return folders
            .Select(folder =>
            {
                var paths = pathsByFolder[folder.Id].ToList();
                return new LibraryAlbum(new LibraryFolder(folder.Id, folder.Path), paths.Count, AlbumTreeBuilder.Build(folder.Path, paths));
            })
            .ToList();
    }

    /// <summary>
    /// Walks every watched folder and reconciles it with the database by path, size and mtime.
    /// A folder that cannot be found right now (unplugged drive) is skipped, not emptied,
    /// so its screenshots are still known when it comes back.
    /// </summary>
    public async Task<ScanReport> ScanAsync(CancellationToken cancellationToken = default)
    {
        await _scanGate.WaitAsync(cancellationToken);
        try
        {
            var total = new ScanReport(0, 0, 0);

            foreach (var folder in await _images.GetFoldersAsync(cancellationToken))
            {
                total = total.Plus(await ScanOneCoreAsync(folder, cancellationToken));
            }

            return total;
        }
        finally
        {
            _scanGate.Release();
        }
    }

    /// <summary>
    /// Scans one watched folder the way <see cref="ScanAsync"/> does. An unknown id (for example an album removed
    /// a moment ago) and a folder that cannot be found right now both report nothing.
    /// </summary>
    public async Task<ScanReport> ScanFolderAsync(long folderId, CancellationToken cancellationToken = default)
    {
        await _scanGate.WaitAsync(cancellationToken);
        try
        {
            // Looked up inside the gate: a removal that ran first must be seen.
            var folder = (await _images.GetFoldersAsync(cancellationToken)).FirstOrDefault(f => f.Id == folderId);
            return folder is null ? new ScanReport(0, 0, 0) : await ScanOneCoreAsync(folder, cancellationToken);
        }
        finally
        {
            _scanGate.Release();
        }
    }

    // The caller holds _scanGate. The gate is not reentrant, so nothing under it may take it again.
    private async Task<ScanReport> ScanOneCoreAsync(FolderRow folder, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(folder.Path))
        {
            return new ScanReport(0, 0, 0);
        }

        // Walking the disk blocks, so it runs off the caller's thread.
        var onDisk = await Task.Run(() => ScreenshotFileFinder.Find(folder.Path).ToList(), cancellationToken);
        var known = await _images.GetKnownImagesAsync(folder.Id, cancellationToken);

        var plan = ScanPlanner.Plan(onDisk, known);
        var requeued = await _images.ApplyScanAsync(folder.Id, plan, cancellationToken);

        return new ScanReport(plan.Added.Count, plan.Changed.Count, plan.RemovedIds.Count)
        {
            AddedPaths = [.. plan.Added.Select(f => f.Path)],
            ChangedPaths = [.. plan.Changed.Select(c => c.File.Path)],
            Requeued = requeued,
        };
    }
}
