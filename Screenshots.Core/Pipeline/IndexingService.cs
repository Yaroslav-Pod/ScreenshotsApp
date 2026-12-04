using Screenshots.Core.Storage;

namespace Screenshots.Core.Pipeline;

/// <summary>
/// The Pipeline module's entry point: runs the stages over the library on one background task,
/// newest screenshots first, and reports progress.
/// </summary>
public sealed class IndexingService
{
    private readonly StageRunner _runner;
    private readonly StageRepository _queue;
    private readonly TimeProvider _time;

    // Guards the fields below. Start and the loop's decision to stop must not interleave,
    // otherwise a Start that arrives just as the loop finds the queue empty would be lost.
    private readonly object _gate = new();
    private CancellationTokenSource? _cancellation;
    private Task _loop = Task.CompletedTask;
    private bool _running;
    private bool _startedAgain;
    private bool _paused;

    // True once work that a killed run left Processing has been put back. Done once per service, because from then on
    // every Processing row belongs to this run.
    private bool _interruptedReset;

    // Wakes the loop when the earliest failed screenshot is due again (see LoopAsync). Guarded by _gate.
    private ITimer? _retryTimer;

    // Set once by ShutDownAsync and never cleared. Read without the gate by Raise, so it is volatile.
    private volatile bool _shutDown;

    internal IndexingService(StageRunner runner, StageRepository queue, TimeProvider? time = null)
    {
        _runner = runner;
        _queue = queue;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// Raised on a background thread at the start, after every screenshot, and when the loop ends.
    /// A handler that touches the UI must hop to the UI thread itself.
    /// </summary>
    public event EventHandler<IndexingStatus>? StatusChanged;

    /// <summary>True from <see cref="PauseAsync"/> until <see cref="Resume"/>.</summary>
    public bool IsPaused
    {
        get
        {
            lock (_gate)
            {
                return _paused;
            }
        }
    }

    /// <summary>
    /// Makes sure the queue is being worked through. Call it after a scan or at app start; calling it
    /// while the loop runs makes the loop look at the queue again before it stops. While paused, or after
    /// <see cref="ShutDownAsync"/>, it does nothing.
    /// </summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_paused || _shutDown)
            {
                return;
            }

            if (_running)
            {
                _startedAgain = true;
                return;
            }

            _running = true;
            _startedAgain = false;
            _retryTimer?.Dispose();
            _retryTimer = null;
            _cancellation = new CancellationTokenSource();
            var token = _cancellation.Token;
            _loop = Task.Run(() => LoopAsync(token), CancellationToken.None);
        }
    }

    /// <summary>The most prioritized paths that are remembered; SQLite limits the parameters of one query.</summary>
    internal const int MaxPrioritizedPaths = 200;

    // Paths in the order they were prioritized, the newest last. Guarded by itself, not by _gate.
    private readonly List<string> _prioritized = [];

    /// <summary>
    /// Asks the loop to take the screenshots at these paths before the others (the others keep the newest-first
    /// order). Only the last 200 paths are kept, counting in the order given; older ones fall back to the normal
    /// order. A path leaves the list when the loop has processed it. Does not start the loop: call
    /// <see cref="Start"/> after it.
    /// </summary>
    public void Prioritize(IEnumerable<string> paths)
    {
        lock (_prioritized)
        {
            foreach (var path in paths)
            {
                _prioritized.Remove(path);
                _prioritized.Add(path);
            }

            if (_prioritized.Count > MaxPrioritizedPaths)
            {
                _prioritized.RemoveRange(0, _prioritized.Count - MaxPrioritizedPaths);
            }
        }
    }

    // Newest prioritized path first, so a fresh file is not behind an older one.
    private List<string> PrioritizedSnapshot()
    {
        lock (_prioritized)
        {
            var copy = new List<string>(_prioritized);
            copy.Reverse();
            return copy;
        }
    }

    private void Forget(string path)
    {
        lock (_prioritized)
        {
            _prioritized.Remove(path);
        }
    }

    /// <summary>Cancels the running stage and waits until the loop has ended. Safe to call when idle.</summary>
    public async Task StopAsync()
    {
        Task loop;
        lock (_gate)
        {
            _cancellation?.Cancel();
            loop = _loop;
        }

        await loop;
    }

    /// <summary>
    /// Ends the service for good, for when the app closes: cancels the running stage (its screenshot goes back to
    /// Pending, no attempt counted), waits until the loop has ended, and from then on <see cref="Start"/>,
    /// <see cref="Resume"/> and <see cref="RetryFailedAsync"/> do nothing. It raises no <see cref="StatusChanged"/> from
    /// the moment it is called, so a listener that is already gone is never called by the loop's last status.
    /// Safe to call twice and when idle. It never blocks the calling thread.
    /// </summary>
    public async Task ShutDownAsync()
    {
        Task loop;
        lock (_gate)
        {
            _shutDown = true;
            _retryTimer?.Dispose();
            _retryTimer = null;
            _cancellation?.Cancel();
            loop = _loop;
        }

        await loop;
    }

    /// <summary>
    /// Pauses: the screenshot in progress is cancelled and goes back to Pending, and nothing runs
    /// until <see cref="Resume"/>. Raises a status with <see cref="IndexingStatus.IsPaused"/> set,
    /// also when the loop was idle. Safe to call when already paused.
    /// </summary>
    public async Task PauseAsync()
    {
        Task loop;
        bool loopWasRunning;
        lock (_gate)
        {
            _paused = true;
            loopWasRunning = _running;
            _cancellation?.Cancel();
            loop = _loop;
        }

        await loop;

        // A run that starts paused never starts the loop, so the work a killed run left Processing is put back here.
        if (!loopWasRunning && !_shutDown)
        {
            try
            {
                await ResetInterruptedOnceAsync(CancellationToken.None);
            }
            catch (Exception)
            {
                // Not reset yet: the loop tries again when it starts. A pause must not fail because of it.
            }
        }

        // A running loop reports its own end; an idle one has nobody to tell the listeners.
        if (!loopWasRunning && !_shutDown)
        {
            Raise(await FinalStatusAsync(error: null));
        }
    }

    private async Task ResetInterruptedOnceAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_interruptedReset)
            {
                return;
            }
        }

        await _queue.ResetInterruptedAsync(cancellationToken);

        lock (_gate)
        {
            _interruptedReset = true;
        }
    }

    /// <summary>Counts per stage (done, failed, available) and the screenshots with errors, read from the database.</summary>
    public Task<ProcessingProgress> GetProgressAsync(CancellationToken cancellationToken = default) =>
        _runner.GetStageProgressAsync(cancellationToken);

    /// <summary>
    /// Puts the screenshots that gave up (a stage failed with every attempt used) back in the queue with their
    /// attempts reset, then calls <see cref="Start"/>. While paused it only resets; the work runs after
    /// <see cref="Resume"/>. Returns how many screenshots were put back.
    /// </summary>
    public async Task<int> RetryFailedAsync(CancellationToken cancellationToken = default)
    {
        if (_shutDown)
        {
            return 0;
        }

        var screenshots = await _runner.ResetFailedAsync(cancellationToken);
        Start();
        return screenshots;
    }

    /// <summary>Ends a pause and works through the queue again.</summary>
    public void Resume()
    {
        lock (_gate)
        {
            _paused = false;
        }

        Start();
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        string? error = null;
        var endedBecauseQueueIsEmpty = false;
        try
        {
            // Work that was running when the app last stopped is back in the queue.
            await ResetInterruptedOnceAsync(cancellationToken);
            Raise(await StatusAsync(isRunning: true, lastProcessedId: null, error: null, cancellationToken));

            while (true)
            {
                var image = await _runner.RunNextAsync(PrioritizedSnapshot(), cancellationToken);
                if (image is not null)
                {
                    Forget(image.Path);
                    Raise(await StatusAsync(isRunning: true, image.Id, error: null, cancellationToken));
                    continue;
                }

                // Nothing is due. A failure that still waits is not lost: a timer calls Start when the first one is due.
                // Read before the lock; if it is stale, the next Start looks at the queue again anyway.
                var nextRetry = await _runner.GetNextRetryAsync(cancellationToken);

                lock (_gate)
                {
                    if (_startedAgain)
                    {
                        _startedAgain = false;
                        continue;
                    }

                    _running = false;
                    endedBecauseQueueIsEmpty = true;
                    ArmRetryTimer(nextRetry);
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Stopped on purpose.
        }
        catch (Exception ex)
        {
            // The loop runs on its own task, so nobody can catch this above it: report it in the status.
            error = ex.Message;
        }

        // A normal end already cleared the flag under the lock; clearing it again here could undo a
        // Start that came in since. Stopping or failing leaves it set, so clear it now.
        if (!endedBecauseQueueIsEmpty)
        {
            lock (_gate)
            {
                _running = false;
            }
        }

        Raise(await FinalStatusAsync(error));
    }

    // Called with _gate held. Start does nothing while paused or shut down, so a timer that fires then is harmless.
    private void ArmRetryTimer(DateTimeOffset? due)
    {
        _retryTimer?.Dispose();
        _retryTimer = null;
        if (due is null || _shutDown)
        {
            return;
        }

        // At least a second, so a row that is due right now cannot make the loop spin.
        var wait = due.Value - _time.GetUtcNow();
        if (wait < TimeSpan.FromSeconds(1))
        {
            wait = TimeSpan.FromSeconds(1);
        }

        _retryTimer = _time.CreateTimer(_ => Start(), null, wait, Timeout.InfiniteTimeSpan);
    }

    private async Task<IndexingStatus> StatusAsync(bool isRunning, long? lastProcessedId, string? error, CancellationToken cancellationToken)
    {
        var (total, remaining) = await _runner.GetProgressAsync(cancellationToken);
        return new IndexingStatus(isRunning, total, remaining, lastProcessedId, error, IsPaused);
    }

    // After a stop the token is cancelled, so the counts are read without it.
    private async Task<IndexingStatus> FinalStatusAsync(string? error)
    {
        try
        {
            return await StatusAsync(isRunning: false, lastProcessedId: null, error, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // If even counting fails (database gone), still tell listeners the loop has ended.
            return new IndexingStatus(false, 0, 0, null, error ?? ex.Message, IsPaused);
        }
    }

    private void Raise(IndexingStatus status)
    {
        if (!_shutDown)
        {
            StatusChanged?.Invoke(this, status);
        }
    }
}
