using System.Globalization;
using Dapper;
using Screenshots.Core.Abstractions;

namespace Screenshots.Core.Storage;

/// <summary>All SQL for the <c>image_stage</c> table, which is the queue of background work.</summary>
internal sealed class StageRepository
{
    private readonly Database _db;
    private readonly TimeProvider _time;

    public StageRepository(Database db, TimeProvider? time = null)
    {
        _db = db;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The clock every wait of the queue is measured with.</summary>
    public DateTimeOffset UtcNow => _time.GetUtcNow();

    /// <summary>Puts work that was running when the app stopped back in the queue.</summary>
    public Task ResetInterruptedAsync(CancellationToken cancellationToken = default) =>
        _db.WriteAsync(
            (connection, transaction) => connection.ExecuteAsync(new CommandDefinition(
                "UPDATE image_stage SET status = @pending WHERE status = @processing",
                new { pending = (int)StageState.Pending, processing = (int)StageState.Processing },
                transaction,
                cancellationToken: cancellationToken)),
            cancellationToken);

    /// <summary>
    /// The newest screenshot (ties: highest id) that still has work for at least one of the
    /// given stages, or null. Only available stages are passed in, so a missing model never
    /// makes a screenshot look unfinished.
    /// </summary>
    public async Task<ImageRef?> FindNextAsync(
        IReadOnlyList<StagePlan> availableStages,
        int maxAttempts,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? firstPaths = null,
        IReadOnlyList<TimeSpan>? retryDelays = null)
    {
        var (condition, parameters) = BuildNeedsWork(availableStages, maxAttempts, retryDelays, _time.GetUtcNow());

        // Screenshots at these paths (that still have work) go before the others. Each path is a parameter, so
        // the list is limited: the caller keeps it short.
        var order = "i.mtime DESC, i.id DESC";
        if (firstPaths is { Count: > 0 })
        {
            var names = new List<string>();
            for (var index = 0; index < firstPaths.Count; index++)
            {
                var name = "first" + index.ToString(CultureInfo.InvariantCulture);
                parameters.Add(name, firstPaths[index]);
                names.Add("@" + name);
            }

            order = $"(CASE WHEN i.path IN ({string.Join(", ", names)}) THEN 0 ELSE 1 END), {order}";
        }

        using var connection = _db.OpenRead();
        return await connection.QueryFirstOrDefaultAsync<ImageRef>(new CommandDefinition(
            $"SELECT i.id AS Id, i.path AS Path FROM images i WHERE {condition} ORDER BY {order} LIMIT 1",
            parameters,
            cancellationToken: cancellationToken));
    }

    /// <summary>How many screenshots still have work for at least one of the given stages.</summary>
    public async Task<int> CountRemainingAsync(
        IReadOnlyList<StagePlan> availableStages,
        int maxAttempts,
        CancellationToken cancellationToken = default,
        IReadOnlyList<TimeSpan>? retryDelays = null)
    {
        var (condition, parameters) = BuildNeedsWork(availableStages, maxAttempts, retryDelays, _time.GetUtcNow());

        using var connection = _db.OpenRead();
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            $"SELECT COUNT(*) FROM images i WHERE {condition}",
            parameters,
            cancellationToken: cancellationToken));
    }

    /// <summary>How many screenshots the library has; the denominator of the progress.</summary>
    public async Task<int> CountImagesAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _db.OpenRead();
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM images",
            cancellationToken: cancellationToken));
    }

    /// <summary>
    /// For one stage: how many screenshots are done (a Done row at the stage's version or newer) and how many failed
    /// for good (a Failed row at that version or newer with every attempt used). These are the two settled cases of
    /// <see cref="BuildNeedsWork"/>, so done + failed + the screenshots with work left in this stage is every screenshot.
    /// </summary>
    public async Task<(int Done, int Failed)> CountStageAsync(
        StagePlan stage,
        int maxAttempts,
        CancellationToken cancellationToken = default)
    {
        using var connection = _db.OpenRead();
        var counts = await connection.QuerySingleAsync<(long Done, long Failed)>(new CommandDefinition(
            """
            SELECT
                COALESCE(SUM(CASE WHEN status = @done THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN status = @failed AND attempts >= @maxAttempts THEN 1 ELSE 0 END), 0)
            FROM image_stage
            WHERE stage = @stage AND version >= @version
            """,
            new
            {
                stage = stage.Name,
                version = stage.Version,
                maxAttempts,
                done = (int)StageState.Done,
                failed = (int)StageState.Failed,
            },
            cancellationToken: cancellationToken));
        return ((int)counts.Done, (int)counts.Failed);
    }

    /// <summary>How many screenshots have a stage that failed with every attempt used (the gallery's "With errors").</summary>
    public async Task<int> CountFailedScreenshotsAsync(int maxAttempts, CancellationToken cancellationToken = default)
    {
        using var connection = _db.OpenRead();
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            $"SELECT COUNT(*) FROM images i WHERE {ImageRepository.AttemptsUsedUp}",
            new { failed = (int)StageState.Failed, maxAttempts },
            cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Puts every Failed row that used all its attempts back to Pending with the attempts at zero, so the loop takes
    /// it again. Returns how many screenshots had such a row. Done rows are not touched; a Failed row with attempts left
    /// keeps its attempts but stops waiting, so it is taken again at once.
    /// </summary>
    public async Task<int> ResetFailedAsync(int maxAttempts, CancellationToken cancellationToken = default)
    {
        var screenshots = 0;
        await _db.WriteAsync(
            async (connection, transaction) =>
            {
                var parameters = new
                {
                    failed = (int)StageState.Failed,
                    pending = (int)StageState.Pending,
                    maxAttempts,
                    now = _time.GetUtcNow().ToUnixTimeSeconds(),
                };

                screenshots = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                    "SELECT COUNT(DISTINCT image_id) FROM image_stage WHERE status = @failed AND attempts >= @maxAttempts",
                    parameters,
                    transaction,
                    cancellationToken: cancellationToken));
                await connection.ExecuteAsync(new CommandDefinition(
                    """
                    UPDATE image_stage
                    SET status = @pending, attempts = 0, last_error = NULL, updated_at = @now
                    WHERE status = @failed AND attempts >= @maxAttempts
                    """,
                    parameters,
                    transaction,
                    cancellationToken: cancellationToken));

                // Rows that still have attempts left only wait for their delay: make them due.
                await connection.ExecuteAsync(new CommandDefinition(
                    "UPDATE image_stage SET updated_at = 0 WHERE status = @failed AND attempts < @maxAttempts",
                    parameters,
                    transaction,
                    cancellationToken: cancellationToken));
            },
            cancellationToken);
        return screenshots;
    }

    /// <summary>The queue rows of one screenshot, by stage name.</summary>
    public async Task<IReadOnlyDictionary<string, StageRow>> GetRowsAsync(long imageId, CancellationToken cancellationToken = default)
    {
        using var connection = _db.OpenRead();
        var rows = await connection.QueryAsync<RawRow>(new CommandDefinition(
            "SELECT stage AS Stage, version AS Version, status AS Status, attempts AS Attempts, last_error AS LastError, updated_at AS UpdatedAt FROM image_stage WHERE image_id = @imageId",
            new { imageId },
            cancellationToken: cancellationToken));

        return rows.ToDictionary(
            r => r.Stage,
            r => new StageRow(r.Stage, (int)r.Version, (StageState)r.Status, (int)r.Attempts, r.LastError, r.UpdatedAt));
    }

    /// <summary>The size and modified time a screenshot's row had at some moment; a scan that sees the file change updates them.</summary>
    public async Task<ImageStamp?> GetStampAsync(long imageId, CancellationToken cancellationToken = default)
    {
        using var connection = _db.OpenRead();
        return await connection.QueryFirstOrDefaultAsync<ImageStamp>(new CommandDefinition(
            "SELECT size AS Size, mtime AS Mtime FROM images WHERE id = @imageId",
            new { imageId },
            cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Records the state of one screenshot in one stage. Failing counts an attempt; finishing clears
    /// the count; moving to a different stage version starts counting again. A screenshot that is no longer in
    /// the library (its row was deleted while a stage ran on it) is ignored: nothing is written and nothing fails.
    /// With a <paramref name="stamp"/>, the write also needs the screenshot's row to still have that size and modified
    /// time: a scan that saw the file change in the meantime has cleared the rows, and the state of the old content
    /// must not come back. Returns whether the row was written.
    /// </summary>
    public async Task<bool> SetStateAsync(
        long imageId,
        string stage,
        int version,
        StageState state,
        string? error,
        CancellationToken cancellationToken = default,
        ImageStamp? stamp = null)
    {
        var written = 0;
        await _db.WriteAsync(
            async (connection, transaction) => written = await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO image_stage (image_id, stage, version, status, attempts, last_error, updated_at)
                SELECT @imageId, @stage, @version, @status, CASE WHEN @status = @failed THEN 1 ELSE 0 END, @error, @now
                WHERE EXISTS (
                    SELECT 1 FROM images
                    WHERE id = @imageId AND (@stampSize IS NULL OR (size = @stampSize AND mtime = @stampMtime)))
                ON CONFLICT (image_id, stage) DO UPDATE SET
                    attempts = CASE
                        WHEN excluded.status IN (@done, @missing) THEN 0
                        WHEN image_stage.version <> excluded.version THEN (CASE WHEN excluded.status = @failed THEN 1 ELSE 0 END)
                        WHEN excluded.status = @failed THEN image_stage.attempts + 1
                        ELSE image_stage.attempts
                    END,
                    version = excluded.version,
                    status = excluded.status,
                    last_error = excluded.last_error,
                    updated_at = excluded.updated_at
                """,
                new
                {
                    imageId,
                    stage,
                    version,
                    status = (int)state,
                    error,
                    now = _time.GetUtcNow().ToUnixTimeSeconds(),
                    done = (int)StageState.Done,
                    failed = (int)StageState.Failed,
                    missing = (int)StageState.Missing,
                    stampSize = stamp?.Size,
                    stampMtime = stamp?.Mtime,
                },
                transaction,
                cancellationToken: cancellationToken)),
            cancellationToken);
        return written > 0;
    }

    // A stage is settled for a screenshot when its row is at least as new as the stage and is Done, Missing
    // (the file is gone; the next scan decides), or Failed with every attempt used. Anything else (no row, older version, Pending, Processing,
    // Unavailable, Failed with attempts left) is work. The text is built from constants and the
    // position in the list; the stage names and versions travel as parameters.
    // A Failed row with attempts left also counts as settled while its wait is not over: it is not work yet. The wait
    // depends on the attempts used (retryDelays[attempts - 1]); the delays travel as parameters, in seconds.
    private static (string Condition, DynamicParameters Parameters) BuildNeedsWork(
        IReadOnlyList<StagePlan> stages,
        int maxAttempts,
        IReadOnlyList<TimeSpan>? retryDelays,
        DateTimeOffset now)
    {
        var parameters = new DynamicParameters();
        parameters.Add("maxAttempts", maxAttempts);
        parameters.Add("done", (int)StageState.Done);
        parameters.Add("failed", (int)StageState.Failed);
        parameters.Add("missing", (int)StageState.Missing);
        var waiting = WaitingCondition(parameters, retryDelays, now);

        if (stages.Count == 0)
        {
            return ("0", parameters);
        }

        var conditions = new List<string>();
        for (var index = 0; index < stages.Count; index++)
        {
            var n = index.ToString(CultureInfo.InvariantCulture);
            parameters.Add("stage" + n, stages[index].Name);
            parameters.Add("version" + n, stages[index].Version);
            conditions.Add(
                $"""
                NOT EXISTS (
                    SELECT 1 FROM image_stage s
                    WHERE s.image_id = i.id AND s.stage = @stage{n} AND s.version >= @version{n}
                      AND (s.status = @done OR s.status = @missing OR (s.status = @failed AND s.attempts >= @maxAttempts){waiting}))
                """);
        }

        return (string.Join(" OR ", conditions), parameters);
    }

    // The SQL for "this Failed row still waits", starting with " OR " so it can be appended to a list of settled cases.
    // Empty without delays. The text is built from constants and the position in the list.
    private static string WaitingCondition(DynamicParameters parameters, IReadOnlyList<TimeSpan>? retryDelays, DateTimeOffset now)
    {
        if (retryDelays is not { Count: > 0 })
        {
            return string.Empty;
        }

        parameters.Add("now", now.ToUnixTimeSeconds());
        var cases = new List<string>();
        for (var index = 0; index < retryDelays.Count; index++)
        {
            var n = index.ToString(CultureInfo.InvariantCulture);
            parameters.Add("retry" + n, (long)retryDelays[index].TotalSeconds);
            cases.Add($"WHEN {index + 1} THEN @retry{n}");
        }

        return $" OR (s.status = @failed AND s.updated_at + CASE s.attempts {string.Join(" ", cases)} ELSE 0 END > @now)";
    }

    /// <summary>
    /// When the first Failed row with attempts left of one of the given stages is due again, or null when none waits.
    /// A row that is already due is work and is found by <see cref="FindNextAsync"/>, so this is for an empty queue.
    /// </summary>
    public async Task<DateTimeOffset?> NextRetryAsync(
        IReadOnlyList<StagePlan> availableStages,
        int maxAttempts,
        IReadOnlyList<TimeSpan> retryDelays,
        CancellationToken cancellationToken = default)
    {
        if (availableStages.Count == 0 || retryDelays.Count == 0)
        {
            return null;
        }

        var parameters = new DynamicParameters();
        parameters.Add("failed", (int)StageState.Failed);
        parameters.Add("maxAttempts", maxAttempts);
        var cases = new List<string>();
        for (var index = 0; index < retryDelays.Count; index++)
        {
            var n = index.ToString(CultureInfo.InvariantCulture);
            parameters.Add("retry" + n, (long)retryDelays[index].TotalSeconds);
            cases.Add($"WHEN {index + 1} THEN @retry{n}");
        }

        var stages = new List<string>();
        for (var index = 0; index < availableStages.Count; index++)
        {
            var n = index.ToString(CultureInfo.InvariantCulture);
            parameters.Add("stage" + n, availableStages[index].Name);
            parameters.Add("version" + n, availableStages[index].Version);
            stages.Add($"(s.stage = @stage{n} AND s.version >= @version{n})");
        }

        using var connection = _db.OpenRead();
        var due = await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
            $"""
            SELECT MIN(s.updated_at + CASE s.attempts {string.Join(" ", cases)} ELSE 0 END)
            FROM image_stage s
            WHERE s.status = @failed AND s.attempts < @maxAttempts AND ({string.Join(" OR ", stages)})
            """,
            parameters,
            cancellationToken: cancellationToken));
        return due is null ? null : DateTimeOffset.FromUnixTimeSeconds(due.Value);
    }

    private sealed record RawRow(string Stage, long Version, long Status, long Attempts, string? LastError, long UpdatedAt);
}
