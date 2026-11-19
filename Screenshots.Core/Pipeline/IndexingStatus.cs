namespace Screenshots.Core.Pipeline;

/// <summary>
/// A snapshot of the background work, raised by <see cref="IndexingService"/> after every screenshot.
/// </summary>
/// <param name="IsRunning">True while the background loop is working through the queue.</param>
/// <param name="Total">All screenshots in the library.</param>
/// <param name="Remaining">Screenshots that still have work for an available stage.</param>
/// <param name="LastProcessedId">The screenshot just finished with, or null for a status that is not about one.</param>
/// <param name="Error">Why the loop stopped when something unexpected broke (a database error); otherwise null.</param>
/// <param name="IsPaused">True while the user has paused the work; the loop does not run until it is resumed.</param>
public sealed record IndexingStatus(
    bool IsRunning,
    int Total,
    int Remaining,
    long? LastProcessedId = null,
    string? Error = null,
    bool IsPaused = false)
{
    /// <summary>Screenshots with nothing left to do.</summary>
    public int Done => Total - Remaining;
}
