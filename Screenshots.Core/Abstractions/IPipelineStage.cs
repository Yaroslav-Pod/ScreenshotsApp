namespace Screenshots.Core.Abstractions;

/// <summary>
/// One kind of processing applied to every screenshot (metadata, thumbnail; later text recognition and so on).
/// The runner keeps one queue row per screenshot and stage and calls <see cref="RunAsync"/> when the row is
/// missing, unfinished, or was made by an older <see cref="Version"/>. Adding a stage means implementing this
/// interface and registering it; the runner and the tables stay as they are.
/// </summary>
public interface IPipelineStage
{
    /// <summary>Stable name stored in the queue, e.g. "thumbnail". Unique among stages.</summary>
    string Name { get; }

    /// <summary>Bump when the stage's output changes; screenshots done by an older version are processed again.</summary>
    int Version { get; }

    /// <summary>False when something the stage needs (a model file) is missing. The app keeps working without it.</summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Processes one screenshot and stores the result itself. Throws when it cannot;
    /// the runner records the failure and moves on.
    /// </summary>
    Task RunAsync(ImageRef image, CancellationToken cancellationToken);
}

/// <summary>The screenshot a stage is asked to process.</summary>
public sealed record ImageRef(long Id, string Path);
