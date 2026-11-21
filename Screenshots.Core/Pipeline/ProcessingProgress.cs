namespace Screenshots.Core.Pipeline;

/// <summary>Where one stage stands over the whole library.</summary>
/// <param name="Name">The stage's name (<c>metadata</c>, <c>thumbnail</c>, <c>ocr</c>).</param>
/// <param name="Done">Screenshots finished with the stage's current version.</param>
/// <param name="Failed">Screenshots the stage gave up on (every attempt used) at its current version.</param>
/// <param name="Total">Every screenshot in the library.</param>
/// <param name="IsAvailable">False when the stage cannot run (the OCR model is missing); Done and Failed are then 0.</param>
public sealed record StageProgress(string Name, int Done, int Failed, int Total, bool IsAvailable);

/// <summary>The per-stage progress and the number of screenshots with errors, as the Settings page shows them.</summary>
/// <param name="Stages">One entry per registered stage, in the order the stages run.</param>
/// <param name="FailedScreenshots">
/// Screenshots with at least one stage that failed with every attempt used: the same rule as the gallery's "With errors" filter.
/// </param>
public sealed record ProcessingProgress(IReadOnlyList<StageProgress> Stages, int FailedScreenshots);
