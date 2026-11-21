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
/// State of the Gallery page: every screenshot of every album as one flat list, with the first-run state and the model
/// bar on top of what every grid has (<see cref="ScreenshotListViewModel"/>). One instance lives for the whole run, so
/// the list is still there when the page is recreated by navigation. The list is read again only when the Albums view
/// model reports a real change.
/// </summary>
public sealed partial class GalleryViewModel : ScreenshotListViewModel
{
    private readonly AlbumsViewModel _albums;

    private IReadOnlyList<AlbumOption> _albumOptions = [];

    public GalleryViewModel(
        LibraryService library,
        IndexingService indexing,
        ScreenshotDetailService details,
        SearchService search,
        AlbumsViewModel albums,
        ModelViewModel model,
        AppSettings settings)
        : base(library, indexing, details, search, settings)
    {
        _albums = albums;
        Model = model;

        _albums.LibraryChanged += (_, _) => _ = ReloadAsync();
    }

    /// <summary>True when at least one album (watched folder) exists.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirstRun))]
    [NotifyPropertyChangedFor(nameof(IsToolbarVisible))]
    [NotifyPropertyChangedFor(nameof(IsInfoPanelVisible))]
    [NotifyPropertyChangedFor(nameof(IsNoMatch))]
    [NotifyPropertyChangedFor(nameof(IsNoScreenshots))]
    [NotifyPropertyChangedFor(nameof(IsNoResults))]
    public partial bool HasAlbums { get; private set; }

    /// <summary>The model recognition state, for the bar above the grid.</summary>
    public ModelViewModel Model { get; }

    /// <summary>Same command as the Albums page's button: one add-folder flow, one busy state.</summary>
    public IAsyncRelayCommand AddFolderCommand => _albums.AddFolderCommand;

    // Without an album there is nothing to read: the page shows its first-run state.
    protected override bool HasContext => HasAlbums;

    // The info panel names a screenshot's album from these.
    protected override IReadOnlyList<AlbumOption> InfoAlbums => _albumOptions;

    /// <summary>Reads the list once, the first time the page is shown. Also looks for the model, so the bar is right without a visit to Settings.</summary>
    [RelayCommand]
    private Task LoadAsync()
    {
        if (!Model.HasChecked)
        {
            Model.RefreshCommand.Execute(null);
        }

        return HasLoaded ? Task.CompletedTask : ReloadAsync();
    }

    /// <summary>Back to every screenshot. The sort stays.</summary>
    [RelayCommand]
    private void ResetFilters() => FilterIndex = 0;

    /// <summary>What the gallery's read found besides the screenshots: whether an album exists, and the albums.</summary>
    private sealed record GalleryRead(
        GalleryQuery Query,
        IReadOnlyList<LibraryScreenshot> Screenshots,
        bool HasAlbums,
        IReadOnlyList<AlbumOption> Albums)
        : ListRead(Query, Screenshots);

    protected override async Task<ListRead> ReadAsync(GalleryQuery requested)
    {
        var folders = await Library.GetFoldersAsync();
        var screenshots = await Library.GetScreenshotsAsync(requested);

        var albums = folders.Select(f => new AlbumOption(f.Id, FolderName(f.Path), f.Path)).ToList();
        return new GalleryRead(requested, screenshots, folders.Count > 0, albums);
    }

    // A search result is not a GalleryRead: it did not read the albums. The Albums view model has them (it reloads
    // its tree before it reports a change), so the first-run state and the info panel's album names stay right.
    protected override void OnReadApplying(ListRead read) =>
        HasAlbums = read is GalleryRead gallery ? gallery.HasAlbums : _albums.HasAlbums;

    protected override void OnReadApplied(ListRead read)
    {
        if (read is GalleryRead gallery)
        {
            _albumOptions = gallery.Albums;
        }
    }

    // The leaf of the path names the album; a drive root has no leaf, so the whole path is used.
    private static string FolderName(string path)
    {
        var name = System.IO.Path.GetFileName(path);
        return name.Length > 0 ? name : path;
    }
}
