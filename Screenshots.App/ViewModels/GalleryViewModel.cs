using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Screenshots.App.Services;
using Screenshots.Core.Library;
using Screenshots.Core.Pipeline;

namespace Screenshots.App.ViewModels;

/// <summary>
/// State of the Gallery page: every screenshot of every album (or one chosen album) as one flat list, with the album
/// menu, the first-run state and the model bar on top of what every grid has (<see cref="ScreenshotListViewModel"/>).
/// One instance lives for the whole run, so the list is still there when the page is recreated by navigation. The list
/// is read again only when the Albums view model reports a real change.
/// </summary>
public sealed partial class GalleryViewModel : ScreenshotListViewModel
{
    private readonly AlbumsViewModel _albums;

    private readonly AlbumOption _allAlbums;
    private AlbumOption _selectedAlbum;

    public GalleryViewModel(
        LibraryService library,
        IndexingService indexing,
        ScreenshotDetailService details,
        AlbumsViewModel albums,
        ModelViewModel model,
        AppSettings settings)
        : base(library, indexing, details, settings)
    {
        _albums = albums;
        Model = model;
        _allAlbums = new AlbumOption(null, Strings.GetString("GalleryAlbumAll"), null);
        _selectedAlbum = _allAlbums;
        AlbumOptions = [_allAlbums];

        _albums.LibraryChanged += (_, _) => _ = ReloadAsync();
    }

    /// <summary>True when at least one album (watched folder) exists.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirstRun))]
    [NotifyPropertyChangedFor(nameof(IsToolbarVisible))]
    [NotifyPropertyChangedFor(nameof(IsInfoPanelVisible))]
    [NotifyPropertyChangedFor(nameof(IsNoMatch))]
    [NotifyPropertyChangedFor(nameof(IsNoScreenshots))]
    public partial bool HasAlbums { get; private set; }

    /// <summary>The album menu: "All albums", then one entry per album. Replaced after every read; replacing it never reads again.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AlbumOption> AlbumOptions { get; private set; } = [];

    /// <summary>
    /// The chosen album. Setting an option with the same id does nothing, so a rebuilt menu that selects "the same"
    /// album again does not read the list again.
    /// </summary>
    public AlbumOption SelectedAlbum
    {
        get => _selectedAlbum;
        set
        {
            if (value is null || value.Id == _selectedAlbum.Id)
            {
                return;
            }

            _selectedAlbum = value;
            OnPropertyChanged();
            QueryChanged();
        }
    }

    /// <summary>The model recognition state, for the bar above the grid.</summary>
    public ModelViewModel Model { get; }

    /// <summary>Same command as the Albums page's button: one add-folder flow, one busy state.</summary>
    public IAsyncRelayCommand AddFolderCommand => _albums.AddFolderCommand;

    // Without an album there is nothing to read: the page shows its first-run state.
    protected override bool HasContext => HasAlbums;

    protected override IReadOnlyList<AlbumOption> InfoAlbums => AlbumOptions;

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

    /// <summary>Back to every screenshot of every album. The sort stays.</summary>
    [RelayCommand]
    private void ResetFilters()
    {
        ChangingTogether = true;
        try
        {
            FilterIndex = 0;
            _selectedAlbum = _allAlbums;
            OnPropertyChanged(nameof(SelectedAlbum));
        }
        finally
        {
            ChangingTogether = false;
        }

        QueryChanged();
    }

    protected override GalleryQuery BuildQuery() => base.BuildQuery() with { FolderId = _selectedAlbum.Id };

    /// <summary>What the gallery's read found besides the screenshots: the albums, and whether the chosen one was gone.</summary>
    private sealed record GalleryRead(
        GalleryQuery Query,
        IReadOnlyList<LibraryScreenshot> Screenshots,
        bool HasAlbums,
        bool AlbumGone,
        IReadOnlyList<AlbumOption> AlbumOptions,
        GalleryQuery Requested)
        : ListRead(Query, Screenshots);

    protected override async Task<ListRead> ReadAsync(GalleryQuery requested)
    {
        var query = requested;
        var allAlbums = _allAlbums;

        var folders = await Library.GetFoldersAsync();

        // An album that was removed since the last read is dropped from the query: the list shows every album.
        var albumGone = query.FolderId is { } folderId && folders.All(f => f.Id != folderId);
        if (albumGone)
        {
            query = query with { FolderId = null };
        }

        var screenshots = await Library.GetScreenshotsAsync(query);

        var options = new List<AlbumOption> { allAlbums };
        options.AddRange(folders.Select(f => new AlbumOption(f.Id, FolderName(f.Path), f.Path)));
        return new GalleryRead(query, screenshots, folders.Count > 0, albumGone, options, requested);
    }

    protected override void OnReadApplying(ListRead read) => HasAlbums = ((GalleryRead)read).HasAlbums;

    protected override void OnReadApplied(ListRead read)
    {
        var result = (GalleryRead)read;
        AlbumOptions = result.AlbumOptions;

        // The album the user chose was removed: the choice goes back to "All albums" without a second read,
        // because this read already used the query without it.
        // (Only if the user did not pick another album while the read ran.)
        if (result.AlbumGone && _selectedAlbum.Id == result.Requested.FolderId)
        {
            _selectedAlbum = _allAlbums;
            Query = Query with { FolderId = null };
            OnPropertyChanged(nameof(SelectedAlbum));
        }
    }

    // The leaf of the path names the album; a drive root has no leaf, so the whole path is used.
    private static string FolderName(string path)
    {
        var name = System.IO.Path.GetFileName(path);
        return name.Length > 0 ? name : path;
    }
}
