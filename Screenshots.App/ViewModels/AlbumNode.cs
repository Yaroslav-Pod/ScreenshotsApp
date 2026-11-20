using System.Collections.Generic;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Screenshots.App.ViewModels;

/// <summary>
/// One row of the album tree: an album (a watched folder) or a folder inside it. Rebuilt on every read of the
/// albums; the expanded state is carried over to the new node of the same path.
/// </summary>
public sealed partial class AlbumNode : ObservableObject
{
    public AlbumNode(long folderId, string name, string path, int screenshotCount, bool isAlbum, IReadOnlyList<AlbumNode> children)
    {
        FolderId = folderId;
        Name = name;
        Path = path;
        ScreenshotCount = screenshotCount;
        IsAlbum = isAlbum;
        Children = children;
        CountText = screenshotCount.ToString("N0", CultureInfo.CurrentCulture);
    }

    /// <summary>The id of the album this node belongs to (its own id for an album).</summary>
    public long FolderId { get; }

    public string Name { get; }

    /// <summary>The full directory path.</summary>
    public string Path { get; }

    public int ScreenshotCount { get; }

    /// <summary>The count as the list shows it, in the current culture.</summary>
    public string CountText { get; }

    /// <summary>True for a watched folder, false for a folder inside one. Only albums have a menu.</summary>
    public bool IsAlbum { get; }

    public IReadOnlyList<AlbumNode> Children { get; }

    /// <summary>Bound two-way to the tree item, so the choice survives a rebuild of the list.</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    public override string ToString() => Name;
}
