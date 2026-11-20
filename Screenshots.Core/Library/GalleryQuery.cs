namespace Screenshots.Core.Library;

/// <summary>Which screenshots the gallery lists, by what was read from them.</summary>
public enum TextFilter
{
    /// <summary>Every screenshot.</summary>
    All,

    /// <summary>Screenshots with at least one recognized line.</summary>
    WithText,

    /// <summary>Screenshots that were read and had no text.</summary>
    WithoutText,

    /// <summary>Screenshots a stage gave up on after its last attempt.</summary>
    WithErrors,
}

/// <summary>What the gallery list is ordered by.</summary>
public enum GallerySort
{
    /// <summary>The file's last write time.</summary>
    Modified,

    /// <summary>The file's creation time; the write time while the creation time is not read yet.</summary>
    Created,

    /// <summary>File name, ignoring case.</summary>
    Name,

    /// <summary>File size in bytes.</summary>
    Size,

    /// <summary>Width divided by height. Screenshots whose size is not read yet come last in either direction.</summary>
    AspectRatio,
}

/// <summary>Which end of the sort comes first.</summary>
public enum SortDirection
{
    /// <summary>Newest, largest, widest, Z to A first.</summary>
    Descending,

    /// <summary>Oldest, smallest, narrowest, A to Z first.</summary>
    Ascending,
}

/// <summary>What the gallery asks the library for: a text filter, an order and optionally one folder.</summary>
/// <param name="FolderId">Only screenshots of this folder, or null for every folder.</param>
/// <param name="SubfolderPath">
/// Only screenshots inside this directory, at any depth, or null. The path is compared exactly as the scan stored it
/// (ordinal, so case matters).
/// </param>
public sealed record GalleryQuery(
    TextFilter Text = TextFilter.All,
    GallerySort Sort = GallerySort.Modified,
    SortDirection Direction = SortDirection.Descending,
    long? FolderId = null,
    string? SubfolderPath = null)
{
    /// <summary>No filter, newest modified first.</summary>
    public static GalleryQuery Default { get; } = new();

    /// <summary>True when the text filter, the folder or the subfolder narrows the list. The order alone never does.</summary>
    public bool IsFiltered => Text != TextFilter.All || FolderId is not null || SubfolderPath is not null;
}
