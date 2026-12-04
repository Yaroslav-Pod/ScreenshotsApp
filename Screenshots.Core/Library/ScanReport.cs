namespace Screenshots.Core.Library;

/// <summary>How many screenshots a scan found new, changed and gone, and the paths of the new and changed ones.</summary>
public sealed record ScanReport(int Added, int Changed, int Removed)
{
    /// <summary>Full paths of the files that were new to the library.</summary>
    public IReadOnlyList<string> AddedPaths { get; init; } = [];

    /// <summary>Full paths of the files whose size or modified time differed from the stored row.</summary>
    public IReadOnlyList<string> ChangedPaths { get; init; } = [];

    /// <summary>How many screenshots the scan put back in the queue because their file was found again (see <c>StageState.Missing</c>). Not part of equality.</summary>
    public int Requeued { get; init; }

    /// <summary>True when the scan added, changed or removed anything.</summary>
    public bool HasChanges => Added + Changed + Removed > 0;

    // Two reports are equal when their counts are; the path lists are detail and are not compared.
    public bool Equals(ScanReport? other) =>
        other is not null && Added == other.Added && Changed == other.Changed && Removed == other.Removed;

    public override int GetHashCode() => HashCode.Combine(Added, Changed, Removed);

    /// <summary>The sum of two reports, with the paths of both.</summary>
    public ScanReport Plus(ScanReport other) =>
        new(Added + other.Added, Changed + other.Changed, Removed + other.Removed)
        {
            AddedPaths = [.. AddedPaths, .. other.AddedPaths],
            ChangedPaths = [.. ChangedPaths, .. other.ChangedPaths],
            Requeued = Requeued + other.Requeued,
        };
}
