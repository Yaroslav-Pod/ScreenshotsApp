using Screenshots.Core.Abstractions;
using Screenshots.Core.Storage;

namespace Screenshots.Core.Pipeline;

/// <summary>
/// One step of the background loop: take the newest screenshot that has work, run the stages it
/// needs in registration order, and record Done, Failed or Unavailable for each. It knows
/// nothing about what the stages do.
/// </summary>
internal sealed class StageRunner
{
    /// <summary>A stage that failed this many times for one screenshot is left alone until its version changes.</summary>
    public const int MaxAttempts = 3;

    private readonly IReadOnlyList<IPipelineStage> _stages;
    private readonly StageRepository _queue;

    public StageRunner(IEnumerable<IPipelineStage> stages, StageRepository queue)
    {
        _stages = [.. stages];
        _queue = queue;

        var duplicate = _stages.GroupBy(s => s.Name, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new ArgumentException($"Two stages are named '{duplicate.Key}'.", nameof(stages));
        }
    }

    /// <summary>Processes the newest screenshot that has work. Returns it, or null when nothing is left.</summary>
    /// <exception cref="OperationCanceledException">Cancelled; the screenshot in progress is back in the queue.</exception>
    public Task<ImageRef?> RunNextAsync(CancellationToken cancellationToken) =>
        RunNextAsync([], cancellationToken);

    /// <summary>As above, but screenshots at <paramref name="firstPaths"/> that have work are taken before the others.</summary>
    public async Task<ImageRef?> RunNextAsync(IReadOnlyList<string> firstPaths, CancellationToken cancellationToken)
    {
        var next = await _queue.FindNextAsync(AvailablePlans(), MaxAttempts, cancellationToken, firstPaths);
        if (next is null)
        {
            return null;
        }

        await RunStagesAsync(next, cancellationToken);
        return next;
    }

    /// <summary>All screenshots, and how many of them still have work for an available stage.</summary>
    public async Task<(int Total, int Remaining)> GetProgressAsync(CancellationToken cancellationToken)
    {
        var total = await _queue.CountImagesAsync(cancellationToken);
        var remaining = await _queue.CountRemainingAsync(AvailablePlans(), MaxAttempts, cancellationToken);
        return (total, remaining);
    }

    /// <summary>Progress of every registered stage, in registration order. An unavailable stage is reported as such.</summary>
    public async Task<ProcessingProgress> GetStageProgressAsync(CancellationToken cancellationToken)
    {
        var total = await _queue.CountImagesAsync(cancellationToken);
        var stages = new List<StageProgress>(_stages.Count);
        foreach (var stage in _stages)
        {
            if (!stage.IsAvailable)
            {
                stages.Add(new StageProgress(stage.Name, 0, 0, total, IsAvailable: false));
                continue;
            }

            var (done, failed) = await _queue.CountStageAsync(new StagePlan(stage.Name, stage.Version), MaxAttempts, cancellationToken);
            stages.Add(new StageProgress(stage.Name, done, failed, total, IsAvailable: true));
        }

        return new ProcessingProgress(stages, await _queue.CountFailedScreenshotsAsync(MaxAttempts, cancellationToken));
    }

    /// <summary>Puts every screenshot that gave up back in the queue with its attempts reset. Returns how many.</summary>
    public Task<int> ResetFailedAsync(CancellationToken cancellationToken) =>
        _queue.ResetFailedAsync(MaxAttempts, cancellationToken);

    // Read each time: a stage may become available while the app runs.
    private List<StagePlan> AvailablePlans() =>
        [.. _stages.Where(s => s.IsAvailable).Select(s => new StagePlan(s.Name, s.Version))];

    private async Task RunStagesAsync(ImageRef image, CancellationToken cancellationToken)
    {
        // Read before the stages run. If a scan sees the file change meanwhile, the stamp no longer matches the
        // row and every write below is refused: nothing is recorded for content that is gone.
        var stamp = await _queue.GetStampAsync(image.Id, cancellationToken);
        var rows = await _queue.GetRowsAsync(image.Id, cancellationToken);

        foreach (var stage in _stages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            rows.TryGetValue(stage.Name, out var row);

            if (!stage.IsAvailable)
            {
                if (row is null)
                {
                    if (!await _queue.SetStateAsync(image.Id, stage.Name, stage.Version, StageState.Unavailable, null, cancellationToken, stamp))
                    {
                        return;
                    }
                }

                continue;
            }

            if (!NeedsRun(stage, row))
            {
                continue;
            }

            // A refused write means the screenshot is gone or changed: later stages would build on the old content
            // (the search index on old OCR lines), so this pass ends here and the next one starts from the new file.
            if (!await _queue.SetStateAsync(image.Id, stage.Name, stage.Version, StageState.Processing, null, cancellationToken, stamp))
            {
                return;
            }

            try
            {
                await stage.RunAsync(image, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Stopped on purpose: no attempt is counted and the screenshot is picked up again later.
                await _queue.SetStateAsync(image.Id, stage.Name, stage.Version, StageState.Pending, null, CancellationToken.None, stamp);
                throw;
            }
            catch (Exception ex)
            {
                // A stage may fail in any way (corrupt file, locked file). The failure is stored
                // with its message, not lost, and the other stages and screenshots carry on.
                if (!await _queue.SetStateAsync(image.Id, stage.Name, stage.Version, StageState.Failed, ex.Message, cancellationToken, stamp))
                {
                    return;
                }

                continue;
            }

            if (!await _queue.SetStateAsync(image.Id, stage.Name, stage.Version, StageState.Done, null, cancellationToken, stamp))
            {
                return;
            }
        }
    }

    // Must agree with the condition in StageRepository.BuildNeedsWork, which picked this screenshot.
    private static bool NeedsRun(IPipelineStage stage, StageRow? row) =>
        row is null
        || row.Version < stage.Version
        || row.State is not (StageState.Done or StageState.Failed)
        || (row.State == StageState.Failed && row.Attempts < MaxAttempts);
}
