namespace Screenshots.Core.Storage;

/// <summary>Where one screenshot is in one stage. The numbers are stored in <c>image_stage.status</c>.</summary>
internal enum StageState
{
    /// <summary>Waiting to run, or interrupted and put back.</summary>
    Pending = 0,

    /// <summary>Running right now.</summary>
    Processing = 1,

    /// <summary>Finished with the stage's current output.</summary>
    Done = 2,

    /// <summary>The stage threw. It is retried until it has used all its attempts.</summary>
    Failed = 3,

    /// <summary>The stage could not run because something it needs is missing.</summary>
    Unavailable = 4,

    /// <summary>The screenshot's file is not on the disk. Settled until the album's next scan removes the screenshot or finds the file again.</summary>
    Missing = 5,
}

/// <summary>The size and modified time (Unix milliseconds UTC) of a file as the <c>images</c> row has them.</summary>
internal sealed record ImageStamp(long Size, long Mtime);

/// <summary>An available stage as the queue queries need to know it.</summary>
internal sealed record StagePlan(string Name, int Version);

/// <summary>One <c>image_stage</c> row.</summary>
internal sealed record StageRow(string Stage, int Version, StageState State, int Attempts, string? LastError, long UpdatedAt = 0);
