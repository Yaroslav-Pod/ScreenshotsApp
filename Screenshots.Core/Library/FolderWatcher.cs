using System.Diagnostics;
using Screenshots.Core.Pipeline;

namespace Screenshots.Core.Library;

/// <summary>The waits the folder watcher uses. Tests pass short ones.</summary>
/// <param name="Debounce">Quiet time after the last file event before the album is scanned.</param>
/// <param name="StableInterval">Time between two looks at a new file that may still be written.</param>
/// <param name="StableTimeout">How long to wait for new files to be complete before scanning anyway.</param>
/// <param name="FolderCheckInterval">How often the albums are compared with the database and the disk.</param>
internal sealed record FolderWatcherOptions(
    TimeSpan Debounce,
    TimeSpan StableInterval,
    TimeSpan StableTimeout,
    TimeSpan FolderCheckInterval)
{
    public static FolderWatcherOptions Default { get; } = new(
        TimeSpan.FromSeconds(1),
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(30));
}

/// <summary>What <see cref="FolderWatcher.LibraryChanged"/> tells its listeners.</summary>
public sealed class LibraryChangedEventArgs(ScanReport report) : EventArgs
{
    /// <summary>What the scan that found the change added, changed and removed.</summary>
    public ScanReport Report { get; } = report;
}

/// <summary>
/// Keeps the library in step with the disk while the app runs: scans every album once at start, then watches
/// every album folder and scans the album again shortly after files in it change. The scan stays the source of
/// truth; the file events only say when to look. Screenshots a scan finds are put first in the pipeline's queue.
/// </summary>
/// <remarks>
/// Nothing here throws to the caller: a failure is kept in <see cref="LastError"/> and the other albums go on.
/// </remarks>
public sealed class FolderWatcher : IDisposable
{
    private readonly LibraryService _library;
    private readonly IndexingService _indexing;
    private readonly FolderWatcherOptions _options;

    // Guards the fields below and every Album's flags. Never held while touching the disk or the database.
    private readonly object _gate = new();
    private readonly Dictionary<long, Album> _albums = [];
    private readonly HashSet<Task> _inFlight = [];
    private readonly SemaphoreSlim _syncGate = new(1, 1);
    private CancellationTokenSource? _cancellation;
    private Timer? _checkTimer;
    private bool _started;
    private bool _stopped;
    private int _scansRun;
    private string? _lastError;

    internal FolderWatcher(LibraryService library, IndexingService indexing, FolderWatcherOptions options)
    {
        _library = library;
        _indexing = indexing;
        _options = options;
    }

    /// <summary>
    /// Raised on a background thread after a scan that found new, changed or removed screenshots. A handler that
    /// touches the UI must hop to the UI thread itself.
    /// </summary>
    public event EventHandler<LibraryChangedEventArgs>? LibraryChanged;

    /// <summary>The message of the last failure (a scan, a watcher, a listener), or null.</summary>
    public string? LastError => Volatile.Read(ref _lastError);

    /// <summary>How many album scans the watcher has started since it began, the first scan at start included.</summary>
    internal int ScansRun => Volatile.Read(ref _scansRun);

    /// <summary>
    /// Starts watching every album, then scans every album once. The returned task ends when that first scan is
    /// done; the watching goes on until <see cref="StopAsync"/>. Does nothing when called a second time.
    /// </summary>
    public async Task StartAsync()
    {
        CancellationToken token;
        lock (_gate)
        {
            if (_started || _stopped)
            {
                return;
            }

            _started = true;
            _cancellation = new CancellationTokenSource();
            token = _cancellation.Token;
            _library.FoldersChanged += OnFoldersChanged;
        }

        await Track(() => StartupAsync(token));
    }

    /// <summary>Stops the watchers and the timers, cancels the scans in progress and waits until they end. Safe to call twice.</summary>
    public async Task StopAsync()
    {
        Album[] albums;
        Task[] pending;
        lock (_gate)
        {
            if (!_stopped)
            {
                _stopped = true;
                _cancellation?.Cancel();
                _library.FoldersChanged -= OnFoldersChanged;
                _checkTimer?.Dispose();
                foreach (var album in _albums.Values)
                {
                    album.Retired = true;
                    album.Timer.Dispose();
                }
            }

            albums = [.. _albums.Values];
            _albums.Clear();
            pending = [.. _inFlight];
        }

        foreach (var album in albums)
        {
            ApplyWatcher(album, shouldWatch: false, recreate: false);
        }

        try
        {
            await Task.WhenAll(pending);
        }
        catch (Exception)
        {
            // Each task already stored its own failure; stopping is not an error.
        }
    }

    public void Dispose() => StopAsync().GetAwaiter().GetResult();

    private async Task StartupAsync(CancellationToken token)
    {
        try
        {
            // The watchers come first, so a file that arrives while the first scan runs is not missed; it only
            // costs one more scan that finds nothing.
            await SyncAsync(skipIfBusy: false, token);

            var total = new ScanReport(0, 0, 0);
            foreach (var folder in await _library.GetFoldersAsync(token))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    Interlocked.Increment(ref _scansRun);
                    total = total.Plus(await _library.ScanFolderAsync(folder.Id, token));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // One album that cannot be scanned must not stop the others.
                    Fail(ex);
                }
            }

            Publish(total);

            lock (_gate)
            {
                if (!_stopped)
                {
                    _checkTimer = new Timer(_ => OnCheckTimer(token), null, _options.FolderCheckInterval, _options.FolderCheckInterval);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Stopped on purpose.
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    private void OnFoldersChanged(object? sender, EventArgs e)
    {
        CancellationToken token;
        lock (_gate)
        {
            if (_stopped || _cancellation is null)
            {
                return;
            }

            token = _cancellation.Token;
        }

        _ = Track(() => SyncAsync(skipIfBusy: false, token));
    }

    private void OnCheckTimer(CancellationToken token)
    {
        try
        {
            _ = Track(() => SyncAsync(skipIfBusy: true, token));
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    // Makes the set of watchers match the albums in the database and the folders on disk: a watcher for each album
    // whose folder exists, none for an album that was removed or whose folder is gone. A folder that comes back
    // gets its watcher and one scan, because files may have changed while nobody watched.
    private async Task SyncAsync(bool skipIfBusy, CancellationToken token)
    {
        var acquired = false;
        try
        {
            acquired = skipIfBusy ? await _syncGate.WaitAsync(0, token) : await WaitAsync(_syncGate, token);
            if (!acquired)
            {
                return;
            }

            var folders = await _library.GetFoldersAsync(token);

            var retired = new List<Album>();
            var current = new List<Album>();
            lock (_gate)
            {
                if (_stopped)
                {
                    return;
                }

                var ids = folders.Select(f => f.Id).ToHashSet();
                foreach (var gone in _albums.Values.Where(a => !ids.Contains(a.Id)).ToList())
                {
                    gone.Retired = true;
                    gone.Timer.Dispose();
                    _albums.Remove(gone.Id);
                    retired.Add(gone);
                }

                foreach (var folder in folders)
                {
                    if (!_albums.TryGetValue(folder.Id, out var album))
                    {
                        album = new Album(folder.Id, folder.Path, state => OnTimer((Album)state!));
                        _albums.Add(folder.Id, album);
                    }

                    current.Add(album);
                }
            }

            foreach (var album in retired)
            {
                ApplyWatcher(album, shouldWatch: false, recreate: false);
            }

            foreach (var album in current)
            {
                token.ThrowIfCancellationRequested();
                SyncAlbum(album);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Stopped on purpose.
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
        finally
        {
            if (acquired)
            {
                _syncGate.Release();
            }
        }
    }

    private static async Task<bool> WaitAsync(SemaphoreSlim gate, CancellationToken token)
    {
        await gate.WaitAsync(token);
        return true;
    }

    private void SyncAlbum(Album album)
    {
        // A new album is scanned by whoever added it, so a watcher made for it schedules nothing.
        var exists = Directory.Exists(album.Path);
        ApplyWatcher(album, exists, recreate: false);

        if (!exists || !HasWatcher(album))
        {
            album.Missing = true;
        }
        else if (album.Missing)
        {
            // The folder is back (or the watcher could not be made before): look at everything once.
            album.Missing = false;
            ScheduleScan(album, rewatch: false);
        }
    }

    private static bool HasWatcher(Album album)
    {
        lock (album.WatcherLock)
        {
            return album.Watcher is not null;
        }
    }

    // Makes the album's watcher exist (shouldWatch) or not. Returns true when a new one was made. Failing to make
    // one (access denied, a path the system refuses) leaves the album without a watcher; the next check tries again.
    private bool ApplyWatcher(Album album, bool shouldWatch, bool recreate)
    {
        lock (album.WatcherLock)
        {
            if (!shouldWatch || recreate)
            {
                album.Watcher?.Dispose();
                album.Watcher = null;
            }

            if (!shouldWatch || album.Watcher is not null)
            {
                return false;
            }

            try
            {
                var watcher = new FileSystemWatcher(album.Path)
                {
                    IncludeSubdirectories = true,
                    InternalBufferSize = 64 * 1024,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                };

                // The handlers only note the path and restart the timer: no disk or database work on the
                // watcher's thread, or its buffer would overflow during a burst.
                watcher.Created += (_, e) => OnFileEvent(album, e.FullPath, structural: false);
                watcher.Changed += (_, e) => OnFileEvent(album, e.FullPath, structural: false);
                watcher.Deleted += (_, e) => OnFileEvent(album, e.FullPath, structural: true);
                watcher.Renamed += (_, e) =>
                {
                    OnFileEvent(album, e.OldFullPath, structural: true);
                    OnFileEvent(album, e.FullPath, structural: true);
                };
                watcher.Error += (_, e) => OnWatcherError(album, e.GetException());
                watcher.EnableRaisingEvents = true;

                album.Watcher = watcher;
                return true;
            }
            catch (Exception ex)
            {
                Fail(ex);
                return false;
            }
        }
    }

    // A file event. A change is only interesting for an image file. A delete or rename also counts for a name
    // without an extension, which is how a folder looks: its files may leave without an event of their own.
    private void OnFileEvent(Album album, string path, bool structural)
    {
        try
        {
            var relevant = ScreenshotFileFinder.HasImageExtension(path)
                || (structural && Path.GetExtension(path).Length == 0);
            if (!relevant)
            {
                return;
            }

            lock (_gate)
            {
                if (_stopped || album.Retired)
                {
                    return;
                }

                album.Pending.Add(path);
                album.Timer.Change(_options.Debounce, Timeout.InfiniteTimeSpan);
            }
        }
        catch (Exception)
        {
            // Raised on the watcher's thread, where nothing could catch it; the next event or check recovers.
        }
    }

    // The watcher lost events (buffer overflow) or broke (folder deleted): rebuild it and scan the whole album.
    private void OnWatcherError(Album album, Exception error)
    {
        try
        {
            Fail(error);
            ScheduleScan(album, rewatch: true);
        }
        catch (Exception)
        {
            // See OnFileEvent.
        }
    }

    private void ScheduleScan(Album album, bool rewatch)
    {
        lock (_gate)
        {
            if (_stopped || album.Retired)
            {
                return;
            }

            album.Rewatch |= rewatch;
            album.Timer.Change(_options.Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    private void OnTimer(Album album)
    {
        CancellationToken token;
        lock (_gate)
        {
            if (_stopped || album.Retired || _cancellation is null)
            {
                return;
            }

            if (album.Running)
            {
                // More events came while the album was being scanned: look again once it is done.
                album.Timer.Change(_options.Debounce, Timeout.InfiniteTimeSpan);
                return;
            }

            album.Running = true;
            token = _cancellation.Token;
        }

        _ = Track(() => RunAlbumAsync(album, token));
    }

    private async Task RunAlbumAsync(Album album, CancellationToken token)
    {
        try
        {
            string[] pending;
            bool rewatch;
            lock (_gate)
            {
                pending = [.. album.Pending];
                album.Pending.Clear();
                rewatch = album.Rewatch;
                album.Rewatch = false;
            }

            if (rewatch)
            {
                ApplyWatcher(album, Directory.Exists(album.Path), recreate: true);
            }

            await WaitUntilCompleteAsync(pending, token);

            if (!Directory.Exists(album.Path))
            {
                // Gone for now: drop the watcher, keep the rows. The next check brings the folder back.
                album.Missing = true;
                ApplyWatcher(album, shouldWatch: false, recreate: false);
                return;
            }

            Interlocked.Increment(ref _scansRun);
            Publish(await _library.ScanFolderAsync(album.Id, token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Stopped on purpose.
        }
        catch (Exception ex)
        {
            // This album's scan failed (for example a database error); the others and the watchers go on.
            Fail(ex);
        }
        finally
        {
            lock (_gate)
            {
                album.Running = false;
            }
        }
    }

    // A screenshot may still be written when its "created" event arrives. A file counts as complete when it can be
    // opened for reading with nobody writing and its size is the same at two looks one interval apart. A file that
    // is gone is dropped. After the timeout the scan goes on anyway: a half-written file is seen again when it changes.
    private async Task WaitUntilCompleteAsync(IEnumerable<string> paths, CancellationToken token)
    {
        var waiting = paths.Where(ScreenshotFileFinder.HasImageExtension).ToList();
        if (waiting.Count == 0)
        {
            return;
        }

        var lastSize = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var clock = Stopwatch.StartNew();
        while (waiting.Count > 0 && clock.Elapsed < _options.StableTimeout)
        {
            await Task.Delay(_options.StableInterval, token);

            waiting.RemoveAll(path =>
            {
                var size = ReadSize(path);
                if (size is null)
                {
                    // Busy: keep waiting. Gone: nothing to wait for.
                    return !File.Exists(path);
                }

                var complete = lastSize.TryGetValue(path, out var before) && before == size;
                lastSize[path] = size.Value;
                return complete;
            });
        }
    }

    // The file's length when it can be opened for reading while nobody else writes to it, otherwise null.
    private static long? ReadSize(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return stream.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Publish(ScanReport report)
    {
        // Screenshots put back in the queue (their file is there again) need the indexing loop, but are no change of
        // the library: nothing is announced for them.
        if (!report.HasChanges && report.Requeued == 0)
        {
            return;
        }

        try
        {
            _indexing.Prioritize(report.AddedPaths.Concat(report.ChangedPaths));
            _indexing.Start();
        }
        catch (Exception ex)
        {
            Fail(ex);
        }

        if (!report.HasChanges)
        {
            return;
        }

        try
        {
            LibraryChanged?.Invoke(this, new LibraryChangedEventArgs(report));
        }
        catch (Exception ex)
        {
            // A listener's failure is not the watcher's.
            Fail(ex);
        }
    }

    private void Fail(Exception error) => Volatile.Write(ref _lastError, error.Message);

    // Runs the work on the thread pool and remembers the task so StopAsync can wait for it.
    private Task Track(Func<Task> work)
    {
        Task task;
        lock (_gate)
        {
            if (_stopped)
            {
                return Task.CompletedTask;
            }

            task = Task.Run(work);
            _inFlight.Add(task);
        }

        _ = task.ContinueWith(
            finished =>
            {
                lock (_gate)
                {
                    _inFlight.Remove(finished);
                }
            },
            TaskScheduler.Default);
        return task;
    }

    private sealed class Album
    {
        public Album(long id, string path, TimerCallback onTimer)
        {
            Id = id;
            Path = path;
            Timer = new Timer(onTimer, this, Timeout.Infinite, Timeout.Infinite);
        }

        public long Id { get; }

        public string Path { get; }

        public Timer Timer { get; }

        // Guards Watcher, which is made and disposed on the disk side of things.
        public object WatcherLock { get; } = new();

        public FileSystemWatcher? Watcher { get; set; }

        // The rest is guarded by FolderWatcher._gate, except Missing: the sync step and a scan that finds the folder
        // gone both set it, and a stale value only costs one extra scan.
        public HashSet<string> Pending { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool Rewatch { get; set; }

        public bool Running { get; set; }

        public bool Retired { get; set; }

        public bool Missing { get; set; }
    }
}
