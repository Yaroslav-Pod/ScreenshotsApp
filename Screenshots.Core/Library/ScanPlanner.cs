using Screenshots.Core.Storage;

namespace Screenshots.Core.Library;

/// <summary>A file whose size or mtime differs from the database row <paramref name="Id"/>.</summary>
internal sealed record ChangedFile(long Id, DiskFile File);

/// <summary>What a scan has to do to make the database match the disk.</summary>
internal sealed record ScanPlan(
    IReadOnlyList<DiskFile> Added,
    IReadOnlyList<ChangedFile> Changed,
    IReadOnlyList<long> RemovedIds);

/// <summary>Compares the files on disk with the database rows. Pure: no disk, no database.</summary>
internal static class ScanPlanner
{
    public static ScanPlan Plan(IEnumerable<DiskFile> onDisk, IEnumerable<KnownImage> known)
    {
        // Paths are compared exactly as the OS reported them when the row was written.
        var knownByPath = known.ToDictionary(k => k.Path, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var added = new List<DiskFile>();
        var changed = new List<ChangedFile>();

        foreach (var file in onDisk)
        {
            seen.Add(file.Path);
            if (!knownByPath.TryGetValue(file.Path, out var row))
            {
                added.Add(file);
            }
            else if (row.Size != file.Size || row.Mtime != file.MtimeUnixMs)
            {
                changed.Add(new ChangedFile(row.Id, file));
            }
        }

        var removedIds = knownByPath.Values.Where(k => !seen.Contains(k.Path)).Select(k => k.Id).ToList();
        return new ScanPlan(added, changed, removedIds);
    }
}
