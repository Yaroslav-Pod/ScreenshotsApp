namespace Screenshots.Core.Storage;

/// <summary>An <c>images</c> row as a scan needs it. <paramref name="Mtime"/> is Unix milliseconds, UTC.</summary>
internal sealed record KnownImage(long Id, string Path, long Size, long Mtime);
