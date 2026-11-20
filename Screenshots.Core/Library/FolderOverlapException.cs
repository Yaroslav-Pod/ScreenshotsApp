namespace Screenshots.Core.Library;

/// <summary>How a folder that was asked to be added relates to an album that is already watched.</summary>
public enum FolderOverlap
{
    /// <summary>The new folder lies inside the existing album.</summary>
    Inside,

    /// <summary>The new folder contains the existing album.</summary>
    Contains,
}

/// <summary>
/// A folder cannot be added because it lies inside an album, or contains one: two albums would scan the same
/// files, and a file can belong to one album only.
/// </summary>
public sealed class FolderOverlapException : IOException
{
    public FolderOverlapException(string requestedPath, string existingPath, FolderOverlap kind)
        : base($"'{requestedPath}' overlaps the album '{existingPath}'.")
    {
        RequestedPath = requestedPath;
        ExistingPath = existingPath;
        Kind = kind;
    }

    /// <summary>The folder that was asked to be added.</summary>
    public string RequestedPath { get; }

    /// <summary>The album it overlaps.</summary>
    public string ExistingPath { get; }

    public FolderOverlap Kind { get; }
}
