namespace Screenshots.Core.Library;

/// <summary>Finds the screenshot files under a folder on disk.</summary>
internal static class ScreenshotFileFinder
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".bmp",
    };

    private static readonly EnumerationOptions Options = new()
    {
        RecurseSubdirectories = true,

        // A folder we may not read is skipped instead of failing the whole scan.
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
    };

    /// <summary>Walks <paramref name="folder"/> and its subfolders. Hidden and system entries are skipped.</summary>
    public static IEnumerable<DiskFile> Find(string folder)
    {
        // FileInfo items from a directory listing already carry size and time, so no second disk call per file.
        foreach (var info in new DirectoryInfo(folder).EnumerateFiles("*", Options))
        {
            if (!Extensions.Contains(info.Extension))
            {
                continue;
            }

            yield return new DiskFile(
                info.FullName,
                info.Length,
                new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds());
        }
    }
}
