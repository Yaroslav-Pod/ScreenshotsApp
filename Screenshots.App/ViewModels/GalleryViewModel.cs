using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.App.Services;
using Screenshots.Core.Library;
using Screenshots.Core.Pipeline;

namespace Screenshots.App.ViewModels;

/// <summary>
/// State of the Gallery page: every screenshot of the chosen sort, filter and album as one flat list. One instance lives for the whole run,
/// so the list is still there when the page is recreated by navigation. The list is read again only when the
/// Albums view model reports a real change; a thumbnail the background work finishes updates its tile in place.
/// </summary>
public sealed partial class GalleryViewModel : ObservableObject
{
    private readonly LibraryService _library;
    private readonly AlbumsViewModel _albums;
    private readonly AppSettings _settings;
    private readonly ResourceLoader _strings = new();
    private readonly FileSizeFormats _sizeFormats;
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;

    // The tiles currently shown, so a finished thumbnail finds its tile without a search.
    private Dictionary<long, ScreenshotItem> _itemsById = [];

    // Thumbnail and size updates that arrived while the list was scrolling; applied when it stops.
    private readonly Dictionary<long, LibraryScreenshot?> _pendingPictures = [];
    private bool _isScrollBusy;

    // Screenshots the background work finished while a read was running. The list is replaced at the
    // end of the read, so their thumbnails are applied afterwards.
    private readonly HashSet<long> _finishedWhileReading = [];

    private bool _isReading;
    private bool _readAgain;

    // The query the next read uses. It follows the three toolbar choices below.
    private GalleryQuery _query = GalleryQuery.Default;
    private readonly AlbumOption _allAlbums;
    private AlbumOption _selectedAlbum;

    // True while the choices are changed together, so they cause one read, not one each.
    private bool _changingTogether;

    /// <summary>False until the first read finished, so no empty state flashes on start.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading))]
    [NotifyPropertyChangedFor(nameof(IsFirstRun))]
    [NotifyPropertyChangedFor(nameof(IsToolbarVisible))]
    [NotifyPropertyChangedFor(nameof(IsInfoPanelVisible))]
    [NotifyPropertyChangedFor(nameof(IsNoMatch))]
    [NotifyPropertyChangedFor(nameof(IsNoScreenshots))]
    public partial bool HasLoaded { get; private set; }

    /// <summary>True when at least one album (watched folder) exists.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirstRun))]
    [NotifyPropertyChangedFor(nameof(IsToolbarVisible))]
    [NotifyPropertyChangedFor(nameof(IsInfoPanelVisible))]
    [NotifyPropertyChangedFor(nameof(IsNoMatch))]
    [NotifyPropertyChangedFor(nameof(IsNoScreenshots))]
    public partial bool HasAlbums { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNoMatch))]
    [NotifyPropertyChangedFor(nameof(IsNoScreenshots))]
    public partial int ScreenshotCount { get; private set; }

    /// <summary>True when the list on screen was read with a filter or an album chosen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNoMatch))]
    [NotifyPropertyChangedFor(nameof(IsNoScreenshots))]
    public partial bool IsListFiltered { get; private set; }

    /// <summary>The tiles in the order of the sort. Replaced as a whole by every read.</summary>
    public IReadOnlyList<ScreenshotItem> Items { get; private set; } = [];

    // The sort and direction the list on screen was read with, which the scroll chip names its groups by.
    private GallerySort _listSort = GallerySort.Modified;

    /// <summary>Position of the text filter in the menu: All, With text, Without text, With errors (the order of <see cref="TextFilter"/>).</summary>
    [ObservableProperty]
    public partial int FilterIndex { get; set; }

    /// <summary>Position of the sort in the menu: Date modified, Date created, Name, Size, Aspect ratio (the order of <see cref="GallerySort"/>).</summary>
    [ObservableProperty]
    public partial int SortIndex { get; set; }

    /// <summary>Position of the direction in the menu: Descending, Ascending (the order of <see cref="SortDirection"/>).</summary>
    [ObservableProperty]
    public partial int DirectionIndex { get; set; }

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

    /// <summary>The toolbar is shown except in the first-run state, which has nothing to filter.</summary>
    public bool IsToolbarVisible => !IsFirstRun;

    /// <summary>The info panel is shown when the user left it open and the toolbar is shown (the first-run state has nothing to inspect).</summary>
    public bool IsInfoPanelVisible => IsInfoOpen && IsToolbarVisible;

    /// <summary>The user's choice to show the info panel; kept across restarts.</summary>
    public bool IsInfoOpen
    {
        get => _settings.InfoPanelOpen;
        set
        {
            if (_settings.InfoPanelOpen == value)
            {
                return;
            }

            _settings.InfoPanelOpen = value;
            Info.IsOpen = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsInfoPanelVisible));
        }
    }

    /// <summary>The selected screenshot as the info panel shows it.</summary>
    public InfoPanelViewModel Info { get; }

    /// <summary>The model recognition state, for the bar above the grid.</summary>
    public ModelViewModel Model { get; }

    [ObservableProperty]
    public partial bool IsErrorOpen { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; private set; } = string.Empty;

    public string ErrorTitle => _strings.GetString("LibraryErrorTitle");

    /// <summary>
    /// The id of the tile the user selected, or null. The page keeps it up to date; it survives a re-read
    /// of the list, which clears the control's own selection.
    /// </summary>
    public long? SelectedId
    {
        get => _selectedId;
        set
        {
            _selectedId = value;
            Info.Select(value is { } id ? FindItem(id) : null);
        }
    }

    private long? _selectedId;

    /// <summary>True while a new list is being assigned, so the page can ignore the selection the control clears.</summary>
    public bool IsApplying { get; private set; }

    public bool IsLoading => !HasLoaded;

    /// <summary>No album yet: the page offers to add one.</summary>
    public bool IsFirstRun => HasLoaded && !HasAlbums;

    /// <summary>There are albums but no screenshots in them (an empty folder, or the first scan has not found any).</summary>
    public bool IsNoScreenshots => HasLoaded && HasAlbums && ScreenshotCount == 0 && !IsListFiltered;

    /// <summary>The filter or the album leaves nothing to show; the page offers to reset them.</summary>
    public bool IsNoMatch => HasLoaded && HasAlbums && ScreenshotCount == 0 && IsListFiltered;

    /// <summary>Same command as the Albums page's button: one add-folder flow, one busy state.</summary>
    public IAsyncRelayCommand AddFolderCommand => _albums.AddFolderCommand;

    /// <summary>
    /// True while the grid is scrolling or its scrollbar is dragged. Finished thumbnails and sizes are held back then,
    /// because a tile that loads a new picture or a row that is laid out again makes the grid jump under the user's
    /// hand; they are applied when this goes back to false.
    /// </summary>
    public bool IsScrollBusy
    {
        get => _isScrollBusy;
        set
        {
            if (_isScrollBusy == value)
            {
                return;
            }

            _isScrollBusy = value;
            if (!value)
            {
                ApplyPendingPictures();
            }
        }
    }

    /// <summary>
    /// Raised when a tile's picture size became known after the list was read, so its row has to be laid out again.
    /// Raised once per finished screenshot; the page waits for a quiet moment before it reflows.
    /// </summary>
    public event EventHandler? AspectRatiosChanged;

    /// <summary>Raised just before a new list replaces the old one, so the page can note its scroll position.</summary>
    public event EventHandler? Reloading;

    /// <summary>Raised just after the new list was assigned, so the page can restore selection and scroll position.</summary>
    public event EventHandler? Reloaded;

    public GalleryViewModel(
        LibraryService library,
        IndexingService indexing,
        ScreenshotDetailService details,
        AlbumsViewModel albums,
        ModelViewModel model,
        AppSettings settings)
    {
        _library = library;
        _albums = albums;
        _settings = settings;
        Model = model;
        _allAlbums = new AlbumOption(null, _strings.GetString("GalleryAlbumAll"), null);
        _selectedAlbum = _allAlbums;
        AlbumOptions = [_allAlbums];
        _sizeFormats = new FileSizeFormats(
            _strings.GetString("FileSizeBytes"),
            _strings.GetString("FileSizeKilobytes"),
            _strings.GetString("FileSizeMegabytes"));
        Info = new InfoPanelViewModel(details, indexing, _sizeFormats, () => AlbumOptions) { IsOpen = settings.InfoPanelOpen };

        _albums.LibraryChanged += (_, _) => _ = ReloadAsync();
        indexing.StatusChanged += OnIndexingStatusChanged;
    }

    /// <summary>The tile with this id, or null when it is not in the list (any more).</summary>
    public ScreenshotItem? FindItem(long id) => _itemsById.GetValueOrDefault(id);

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
        _changingTogether = true;
        try
        {
            FilterIndex = 0;
            _selectedAlbum = _allAlbums;
            OnPropertyChanged(nameof(SelectedAlbum));
        }
        finally
        {
            _changingTogether = false;
        }

        QueryChanged();
    }

    partial void OnFilterIndexChanged(int value) => QueryChanged();

    partial void OnSortIndexChanged(int value) => QueryChanged();

    partial void OnDirectionIndexChanged(int value) => QueryChanged();

    /// <summary>Makes every tile load its picture again, after the tile size passed a decode step.</summary>
    public void RefreshPictures()
    {
        foreach (var item in Items)
        {
            item.RefreshPicture();
        }
    }

    /// <summary>The index of the tile with this id, or -1 when it is not in the list.</summary>
    public int IndexOf(long id)
    {
        for (var i = 0; i < Items.Count; i++)
        {
            if (Items[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// The scroll chip's text for the tile at <paramref name="index"/>: the group it falls into under the sort the
    /// list was read with (its month, first letter, size band or orientation). Empty when the index is out of range.
    /// </summary>
    public string BucketLabel(int index)
    {
        if (index < 0 || index >= Items.Count)
        {
            return string.Empty;
        }

        var bucket = SortBucket.For(Items[index].Source, _listSort, CultureInfo.CurrentCulture, TimeZoneInfo.Local);
        return bucket.Kind switch
        {
            SortBucketKind.Text => bucket.Text,
            SortBucketKind.SizeSmall => _strings.GetString("BucketSizeSmall"),
            SortBucketKind.SizeMedium => _strings.GetString("BucketSizeMedium"),
            SortBucketKind.SizeLarge => _strings.GetString("BucketSizeLarge"),
            SortBucketKind.SizeHuge => _strings.GetString("BucketSizeHuge"),
            SortBucketKind.Landscape => _strings.GetString("BucketLandscape"),
            SortBucketKind.Portrait => _strings.GetString("BucketPortrait"),
            SortBucketKind.Square => _strings.GetString("BucketSquare"),
            _ => _strings.GetString("BucketUnknownShape"),
        };
    }

    // Builds the query from the three choices and reads again. Before the first read there is nothing to replace.
    private void QueryChanged()
    {
        if (_changingTogether)
        {
            return;
        }

        _query = new GalleryQuery((TextFilter)FilterIndex, (GallerySort)SortIndex, (SortDirection)DirectionIndex, _selectedAlbum.Id);
        if (HasLoaded)
        {
            _ = ReloadAsync();
        }
    }

    private async Task ReloadAsync()
    {
        // A change that arrives during a read is not lost: the read runs once more when this one ends.
        if (_isReading)
        {
            _readAgain = true;
            return;
        }

        _isReading = true;
        try
        {
            do
            {
                _readAgain = false;
                await ReadOnceAsync();
            }
            while (_readAgain);
        }
        catch (Exception ex)
        {
            // Boundary of a fire-and-forget event and a page load: the failure is shown, not thrown into the UI loop.
            ErrorMessage = ex.Message;
            IsErrorOpen = true;
        }
        finally
        {
            _isReading = false;
        }

        foreach (var id in _finishedWhileReading)
        {
            _ = ShowThumbnailAsync(id);
        }

        _finishedWhileReading.Clear();
    }

    // The database drivers finish "async" calls synchronously, so every Core call goes through
    // Task.Run; otherwise the window would freeze while a big list is read.
    private async Task ReadOnceAsync()
    {
        var formats = _sizeFormats;
        var requested = _query;
        var query = requested;
        var allAlbums = _allAlbums;

        // The items are built completely off the UI thread and assigned once, so the grid
        // rebinds once instead of once per item.
        var result = await Task.Run(async () =>
        {
            var folders = await _library.GetFoldersAsync();

            // An album that was removed since the last read is dropped from the query: the list shows every album.
            var albumGone = query.FolderId is { } folderId && folders.All(f => f.Id != folderId);
            if (albumGone)
            {
                query = query with { FolderId = null };
            }

            var screenshots = await _library.GetScreenshotsAsync(query);

            IReadOnlyList<ScreenshotItem> items = screenshots.Select(s => ScreenshotItem.From(s, formats)).ToList();

            var options = new List<AlbumOption> { allAlbums };
            options.AddRange(folders.Select(f => new AlbumOption(f.Id, FolderName(f.Path), f.Path)));
            return new ReadResult(folders.Count > 0, query, albumGone, items, options);
        });

        var items = result.Items;
        Reloading?.Invoke(this, EventArgs.Empty);

        IsApplying = true;
        try
        {
            _itemsById = items.ToDictionary(item => item.Id);
            _pendingPictures.Clear();
            HasAlbums = result.HasAlbums;
            ScreenshotCount = items.Count;
            IsListFiltered = result.Query.IsFiltered;
            _listSort = result.Query.Sort;
            AlbumOptions = result.AlbumOptions;

            // The album the user chose was removed: the choice goes back to "All albums" without a second read,
            // because this read already used the query without it.
            // (Only if the user did not pick another album while the read ran.)
            if (result.AlbumGone && _selectedAlbum.Id == requested.FolderId)
            {
                _selectedAlbum = _allAlbums;
                _query = _query with { FolderId = null };
                OnPropertyChanged(nameof(SelectedAlbum));
            }

            // Raised by hand, last: the page gives the list to the grid when it hears this, and two empty lists
            // are the same object, which a property setter would take for "no change".
            Items = items;
            OnPropertyChanged(nameof(Items));
        }
        finally
        {
            IsApplying = false;
        }

        // The selected screenshot may be gone after a scan; then nothing is selected.
        if (SelectedId is { } selected && !_itemsById.ContainsKey(selected))
        {
            SelectedId = null;
        }

        // The tiles are new objects: the panel takes the new record of the selected screenshot.
        Info.Select(SelectedId is { } current ? FindItem(current) : null);

        HasLoaded = true;
        Reloaded?.Invoke(this, EventArgs.Empty);
    }

    // The leaf of the path names the album; a drive root has no leaf, so the whole path is used.
    private static string FolderName(string path)
    {
        var name = System.IO.Path.GetFileName(path);
        return name.Length > 0 ? name : path;
    }

    private sealed record ReadResult(
        bool HasAlbums,
        GalleryQuery Query,
        bool AlbumGone,
        IReadOnlyList<ScreenshotItem> Items,
        IReadOnlyList<AlbumOption> AlbumOptions);

    // Raised on the background thread after every finished screenshot.
    private void OnIndexingStatusChanged(object? sender, IndexingStatus status)
    {
        if (status.LastProcessedId is not { } id)
        {
            return;
        }

        if (_uiContext is null)
        {
            OnScreenshotProcessed(id);
        }
        else
        {
            _uiContext.Post(_ => OnScreenshotProcessed(id), null);
        }
    }

    private void OnScreenshotProcessed(long id)
    {
        if (_isReading)
        {
            _finishedWhileReading.Add(id);
            return;
        }

        _ = ShowThumbnailAsync(id);
    }

    private void ApplyPicture(ScreenshotItem item, LibraryScreenshot? screenshot)
    {
        if (screenshot is not null && item.Update(screenshot.ThumbnailPath, screenshot.Width, screenshot.Height))
        {
            AspectRatiosChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ApplyPendingPictures()
    {
        var pending = _pendingPictures.ToList();
        _pendingPictures.Clear();
        foreach (var (id, screenshot) in pending)
        {
            if (_itemsById.TryGetValue(id, out var item))
            {
                ApplyPicture(item, screenshot);
            }
        }
    }

    // Reads just this screenshot, so the list is not rebuilt and keeps its scroll position.
    private async Task ShowThumbnailAsync(long id)
    {
        try
        {
            if (!_itemsById.TryGetValue(id, out var item))
            {
                return;
            }

            var screenshot = await Task.Run(() => _library.GetScreenshotAsync(id));
            if (_isScrollBusy)
            {
                _pendingPictures[id] = screenshot;
                return;
            }

            ApplyPicture(item, screenshot);
        }
        catch (Exception ex)
        {
            // Fire-and-forget from an event: nobody awaits this, so the failure is shown instead of lost.
            ErrorMessage = ex.Message;
            IsErrorOpen = true;
        }
    }
}
