namespace Screenshots.Core.Library;

/// <summary>A screenshot file as found on disk. <paramref name="MtimeUnixMs"/> is the last write time in Unix milliseconds, UTC.</summary>
internal sealed record DiskFile(string Path, long Size, long MtimeUnixMs);
