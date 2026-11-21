using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Screenshots.App.Services;
using Screenshots.Core.Library;
using Screenshots.Core.Pipeline;
using Screenshots.Core.Search;

namespace Screenshots.App.ViewModels;

/// <summary>
/// The screenshot list on the right of the Albums page: the screenshots of the album or folder chosen in the album
/// tree (<see cref="AlbumsViewModel.SelectedNode"/>), with the toolbar choices of every grid. One instance lives for
/// the whole run, so the list is still there when the page comes back from Detail. It is read again when the choice
/// in the tree changes to another folder, when the albums report a change, and when a toolbar choice changes.
/// </summary>
public sealed partial class AlbumGridViewModel : ScreenshotListViewModel
{
    private readonly AlbumsViewModel _albums;

    public AlbumGridViewModel(
        LibraryService library,
        IndexingService indexing,
        ScreenshotDetailService details,
        SearchService search,
        AlbumsViewModel albums,
        AppSettings settings)
        : base(library, indexing, details, search, settings)
    {
        _albums = albums;
        Query = BuildQuery();
        UpdatePath();

        _albums.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(AlbumsViewModel.SelectedNode):
                    OnNodeChanged();
                    break;
                case nameof(AlbumsViewModel.HasLoaded) when _albums.HasLoaded:
                    // The first read of the albums finished: the list can be read for the choice made in it.
                    Query = BuildQuery();
                    _ = ReloadAsync();
                    break;
            }
        };

        _albums.LibraryChanged += (_, _) =>
        {
            if (_albums.HasLoaded)
            {
                _ = ReloadAsync();
            }
        };
    }

    /// <summary>True when at least one album exists.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirstRun))]
    [NotifyPropertyChangedFor(nameof(IsToolbarVisible))]
    [NotifyPropertyChangedFor(nameof(IsInfoPanelVisible))]
    [NotifyPropertyChangedFor(nameof(IsNoMatch))]
    [NotifyPropertyChangedFor(nameof(IsNoScreenshots))]
    [NotifyPropertyChangedFor(nameof(IsNoResults))]
    public partial bool HasAlbums { get; private set; }

    /// <summary>The parts of the chosen folder's path, for the breadcrumb. Replaced as a whole.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PathCrumb> PathParts { get; private set; } = [];

    // Without an album there is nothing to read: the page shows its first-run state.
    protected override bool HasContext => HasAlbums;

    // The album is what the list is made of, so only the text filter makes an empty list "nothing matches".
    protected override bool IsFiltered(GalleryQuery query) => query.Text != TextFilter.All;

    // With no folder chosen the list is empty; a search must not look in every album instead.
    protected override bool IsScopeEmpty(GalleryQuery query) => query.FolderId is null;

    protected override IReadOnlyList<AlbumOption> InfoAlbums =>
        [.. _albums.AllAlbums.Select(a => new AlbumOption(a.FolderId, a.Name, a.Path))];

    /// <summary>Reads the list when the page is shown for the first time and the albums were read before it existed.</summary>
    public void EnsureLoaded()
    {
        if (!HasLoaded && _albums.HasLoaded)
        {
            Query = BuildQuery();
            _ = ReloadAsync();
        }
    }

    /// <summary>Back to every screenshot of the chosen folder. The sort stays.</summary>
    [RelayCommand]
    private void ResetFilters() => FilterIndex = 0;

    protected override GalleryQuery BuildQuery()
    {
        var node = _albums.SelectedNode;
        return base.BuildQuery() with
        {
            FolderId = node?.FolderId,
            SubfolderPath = node is { IsAlbum: false } ? node.Path : null,
        };
    }

    // A new node object for the same folder (the page reloads the albums on every visit) is no change.
    private void OnNodeChanged()
    {
        UpdatePath();

        var query = BuildQuery();
        if (query == Query)
        {
            return;
        }

        // Another folder is another list: it opens at the top.
        RequestScrollReset();
        Query = query;
        if (_albums.HasLoaded)
        {
            _ = ReloadAsync();
        }
    }

    private void UpdatePath()
    {
        var node = _albums.SelectedNode;
        var root = node is null ? null : _albums.AllAlbums.FirstOrDefault(a => a.FolderId == node.FolderId);
        PathParts = node is null || root is null ? [] : PathCrumbs.Build(root.Path, node.Path);
    }

    protected override Task<ListRead> ReadAsync(GalleryQuery requested) =>
        requested.FolderId is null
            ? Task.FromResult(new ListRead(requested, []))
            : ReadFolderAsync(requested);

    private async Task<ListRead> ReadFolderAsync(GalleryQuery requested) =>
        new(requested, await Library.GetScreenshotsAsync(requested));

    protected override void OnReadApplying(ListRead read) => HasAlbums = _albums.HasAlbums;
}
