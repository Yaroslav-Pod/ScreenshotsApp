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
using Screenshots.Core.Search;

namespace Screenshots.App.ViewModels;

/// <summary>
/// State of a screenshot grid: every screenshot of the chosen sort and filter as one flat list, the selected tile with
/// its info panel, and the work that keeps the tiles up to date (thumbnails and sizes that finish in the background).
/// What is read (which album, which folder) is up to the derived class (<see cref="ReadAsync"/>). The list is read again
/// only when the derived class asks for it; a thumbnail the background work finishes updates its tile in place.
/// </summary>
public abstract partial class ScreenshotListViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly ResourceLoader _strings = new();
    private readonly FileSizeFormats _sizeFormats;
    private readonly MatchLabels _matchLabels;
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

    // How long the search waits after the last keystroke.
    private static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(150);

    private readonly SearchService _search;

    // What the next read searches for (trimmed), or null for the normal list.
    private string? _appliedSearch;

    // What the list on screen was searched with (as given to Core, with the space after the last word if there was one), or
    // null when it is the normal list. The words to mark in a text are found with it.
    private string? _shownSearchText;
    private bool _resettingSearchSort;

    // The wait after a keystroke, and the read in progress; a newer query cancels both.
    private CancellationTokenSource? _debounce;
    private CancellationTokenSource? _readCts;

    // The sort and direction the list on screen was read with, which the scroll chip names its groups by.
    private GallerySort _listSort = GallerySort.Modified;

    protected ScreenshotListViewModel(
        LibraryService library,
        IndexingService indexing,
        ScreenshotDetailService details,
        SearchService search,
        AppSettings settings)
    {
        Library = library;
        _search = search;
        _settings = settings;
        _sizeFormats = new FileSizeFormats(
            _strings.GetString("FileSizeBytes"),
            _strings.GetString("FileSizeKilobytes"),
            _strings.GetString("FileSizeMegabytes"));
        _matchLabels = MatchLabels.Load(_strings);
        Info = new InfoPanelViewModel(details, search, indexing, _sizeFormats, () => InfoAlbums) { IsOpen = settings.InfoPanelOpen };

        _indexing = indexing;
        indexing.StatusChanged += OnIndexingStatusChanged;
        AppLifetime.ShuttingDown += OnShuttingDown;
    }

    private readonly IndexingService _indexing;

    // The app is closing: stop hearing the background work, so no tile is updated from now on.
    private void OnShuttingDown(object? sender, EventArgs e)
    {
        AppLifetime.ShuttingDown -= OnShuttingDown;
        _indexing.StatusChanged -= OnIndexingStatusChanged;
    }

    protected LibraryService Library { get; }

    protected ResourceLoader Strings => _strings;

    /// <summary>The query the next read uses. It follows the toolbar choices (<see cref="BuildQuery"/>).</summary>
    protected GalleryQuery Query { get; set; } = GalleryQuery.Default;

    /// <summary>False until the first read finished, so no empty state flashes on start.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading))]
    [NotifyPropertyChangedFor(nameof(IsFirstRun))]
    [NotifyPropertyChangedFor(nameof(IsToolbarVisible))]
    [NotifyPropertyChangedFor(nameof(IsInfoPanelVisible))]
    [NotifyPropertyChangedFor(nameof(IsNoMatch))]
    [NotifyPropertyChangedFor(nameof(IsNoScreenshots))]
    [NotifyPropertyChangedFor(nameof(IsNoResults))]
    public partial bool HasLoaded { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNoMatch))]
    [NotifyPropertyChangedFor(nameof(IsNoScreenshots))]
    [NotifyPropertyChangedFor(nameof(IsNoResults))]
    public partial int ScreenshotCount { get; private set; }

    /// <summary>True when the list on screen was read with a filter or an album chosen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNoMatch))]
    [NotifyPropertyChangedFor(nameof(IsNoScreenshots))]
    public partial bool IsListFiltered { get; private set; }

    /// <summary>What the search box shows. The grid writes what the user types; <see cref="ClearSearchCommand"/> empties it.</summary>
    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    /// <summary>True while the list on screen is the answer to a search (not what is typed: the answer comes after a short wait).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNoMatch))]
    [NotifyPropertyChangedFor(nameof(IsNoScreenshots))]
    [NotifyPropertyChangedFor(nameof(IsNoResults))]
    public partial bool IsSearchShown { get; private set; }

    /// <summary>The count and the time of the search on screen, e.g. "Found: 24 · 38 ms".</summary>
    [ObservableProperty]
    public partial string SearchSummary { get; private set; } = string.Empty;

    /// <summary>The words the search on screen was made for.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoResultsTitle))]
    public partial string ShownSearchText { get; private set; } = string.Empty;

    /// <summary>The title of the "nothing found" state, with the query in it.</summary>
    public string NoResultsTitle =>
        string.Format(CultureInfo.CurrentCulture, _strings.GetString("SearchNoResultsTitleFormat"), ShownSearchText);

    /// <summary>The search found nothing.</summary>
    public bool IsNoResults => HasLoaded && HasContext && IsSearchShown && ScreenshotCount == 0;

    /// <summary>Empties the search box, which brings the normal list back.</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>The tiles in the order of the sort. Replaced as a whole by every read.</summary>
    public IReadOnlyList<ScreenshotItem> Items { get; private set; } = [];

    /// <summary>Position of the text filter in the menu: All, With text, Without text, With errors (the order of <see cref="TextFilter"/>).</summary>
    [ObservableProperty]
    public partial int FilterIndex { get; set; }

    /// <summary>Position of the sort in the menu: Date modified, Date created, Name, Size, Aspect ratio (the order of <see cref="GallerySort"/>).</summary>
    [ObservableProperty]
    public partial int SortIndex { get; set; }

    /// <summary>Position of the direction in the menu: Descending, Ascending (the order of <see cref="SortDirection"/>).</summary>
    [ObservableProperty]
    public partial int DirectionIndex { get; set; }

    /// <summary>
    /// The sort of a search: 0 is by relevance, 1 to 5 are the gallery's sorts in the order of <see cref="GallerySort"/> plus
    /// one. It orders the tiles inside each group of the results. It is the search's own choice, so the gallery's
    /// <see cref="SortIndex"/> is never changed by a search. It goes back to relevance when a search starts from an empty box.
    /// </summary>
    [ObservableProperty]
    public partial int SearchSortIndex { get; set; }

    /// <summary>Position of the direction of a search's sort (the order of <see cref="SortDirection"/>); not used for relevance.</summary>
    [ObservableProperty]
    public partial int SearchDirectionIndex { get; set; }

    /// <summary>
    /// True while what the list is read from exists: for the gallery, at least one album. Without it the list shows its
    /// first-run state and the toolbar is hidden.
    /// </summary>
    protected virtual bool HasContext => true;

    /// <summary>
    /// Whether the query narrows the list, so an empty result means "nothing matches" and not "nothing is here". A list
    /// that is fixed to one album does not count the album as a filter.
    /// </summary>
    protected virtual bool IsFiltered(GalleryQuery query) => query.IsFiltered;

    private bool _scrollResetPending;

    /// <summary>The next list read starts at the top instead of at the scroll position the old list had.</summary>
    protected void RequestScrollReset() => _scrollResetPending = true;

    /// <summary>
    /// True once after <see cref="RequestScrollReset"/>: the control asks while it restores the view after a read, and
    /// then scrolls to the top.
    /// </summary>
    public bool ConsumeScrollReset()
    {
        var pending = _scrollResetPending;
        _scrollResetPending = false;
        return pending;
    }

    /// <summary>
    /// Takes the info panel's open state from the settings again. The setting is shared by every list, and a list that was
    /// not on screen when another one changed it has not heard of the change.
    /// </summary>
    public void SyncInfoOpen()
    {
        if (Info.IsOpen == _settings.InfoPanelOpen)
        {
            return;
        }

        Info.IsOpen = _settings.InfoPanelOpen;
        OnPropertyChanged(nameof(IsInfoOpen));
        OnPropertyChanged(nameof(IsInfoPanelVisible));
    }

    /// <summary>The albums the info panel names a screenshot's album from.</summary>
    protected virtual IReadOnlyList<AlbumOption> InfoAlbums => [];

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

    /// <summary>What the list is read from is missing (no album yet): the page offers to add one.</summary>
    public bool IsFirstRun => HasLoaded && !HasContext;

    /// <summary>There is something to read from but no screenshots in it (an empty folder, or the first scan has not found any).</summary>
    public bool IsNoScreenshots => HasLoaded && HasContext && ScreenshotCount == 0 && !IsListFiltered && !IsSearchShown;

    /// <summary>The filter or the album leaves nothing to show; the page offers to reset them. A search has its own state.</summary>
    public bool IsNoMatch => HasLoaded && HasContext && ScreenshotCount == 0 && IsListFiltered && !IsSearchShown;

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

    /// <summary>
    /// The request that opens <paramref name="id"/> in Detail with this list, in the order on screen now. When Detail
    /// reports the screenshot it ended on, that one becomes the selected tile (unless a new read dropped it).
    /// </summary>
    public DetailRequest CreateDetailRequest(long id) => new(
        Items,
        id,
        InfoAlbums,
        viewedId =>
        {
            if (FindItem(viewedId) is not null)
            {
                SelectedId = viewedId;
            }
        },
        _shownSearchText);

    /// <summary>The tile with this id, or null when it is not in the list (any more).</summary>
    public ScreenshotItem? FindItem(long id) => _itemsById.GetValueOrDefault(id);

    partial void OnFilterIndexChanged(int value) => QueryChanged();

    partial void OnSortIndexChanged(int value) => QueryChanged();

    partial void OnDirectionIndexChanged(int value) => QueryChanged();

    partial void OnSearchSortIndexChanged(int value) => SearchSortChanged();

    partial void OnSearchDirectionIndexChanged(int value) => SearchSortChanged();

    // A search is read again in the new order; with no search on screen the choice only waits for the next one.
    private void SearchSortChanged()
    {
        if (_resettingSearchSort || _appliedSearch is null || !HasLoaded)
        {
            return;
        }

        _readCts?.Cancel();
        _ = ReloadAsync();
    }

    partial void OnSearchTextChanged(string value) => ScheduleSearch(value);

    // The words to search for, or null when the text is no search (empty, blanks, only symbols). Blanks at the start are
    // dropped; blanks at the end become one space, because Core reads a space after the last word as "the word is finished"
    // and no space as "still being typed". So "нала" and "нала " are two searches, "нала" and "нала  " are one.
    private string? SearchTarget(string text)
    {
        if (!_search.HasWords(text))
        {
            return null;
        }

        var words = text.Trim();
        return char.IsWhiteSpace(text[^1]) ? words + " " : words;
    }

    // A change of the box. Going back to the normal list is at once; a search starts when the typing pauses.
    private void ScheduleSearch(string text)
    {
        _debounce?.Cancel();
        _debounce = null;

        var target = SearchTarget(text);
        if (target == _appliedSearch)
        {
            return;
        }

        if (target is null)
        {
            ApplySearch(null);
            return;
        }

        var wait = _debounce = new CancellationTokenSource();
        _ = ApplyAfterDelayAsync(target, wait.Token);
    }

    private async Task ApplyAfterDelayAsync(string target, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(SearchDelay, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // A newer keystroke replaced this one.
            return;
        }

        if (!AppLifetime.IsShuttingDown)
        {
            ApplySearch(target);
        }
    }

    /// <summary>
    /// Starts the search for the box's text now, without the wait (Enter). Returns true when a list will be assigned
    /// soon, so the caller can wait for <see cref="Reloaded"/> before it acts on the results.
    /// </summary>
    public bool SubmitSearch()
    {
        _debounce?.Cancel();
        _debounce = null;

        var target = SearchTarget(SearchText);
        var changed = target != _appliedSearch;
        if (changed)
        {
            ApplySearch(target);
        }

        return HasLoaded && (changed || _isReading);
    }

    // Makes the next read a search for this text (null: the normal list). The read in progress is for an older query.
    private void ApplySearch(string? text)
    {
        // A search that starts from an empty box is a new search: it is by relevance. A search that is only refined keeps the
        // order the user chose.
        if (text is not null && _appliedSearch is null)
        {
            _resettingSearchSort = true;
            SearchSortIndex = 0;
            SearchDirectionIndex = 0;
            _resettingSearchSort = false;
        }

        _appliedSearch = text;
        if (!HasLoaded)
        {
            return;
        }

        // A new query starts at the top; going back to the normal list restores the old position instead.
        if (text is not null)
        {
            RequestScrollReset();
        }

        _readCts?.Cancel();
        _ = ReloadAsync();
    }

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
    /// list was read with (its month, first letter, size band or orientation), or, in a search, its group of results.
    /// Empty when the index is out of range.
    /// </summary>
    public string BucketLabel(int index)
    {
        if (index < 0 || index >= Items.Count)
        {
            return string.Empty;
        }

        // The tiles of a search are in groups: the chip names the group of the tile.
        if (IsSearchShown)
        {
            return Items[index].MatchLabel;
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

    /// <summary>The query for the three toolbar choices; the derived class adds what else narrows the list (the album or folder).</summary>
    protected virtual GalleryQuery BuildQuery() =>
        new((TextFilter)FilterIndex, (GallerySort)SortIndex, (SortDirection)DirectionIndex);

    // Builds the query from the choices and reads again. Before the first read there is nothing to replace.
    protected void QueryChanged()
    {
        Query = BuildQuery();
        if (HasLoaded)
        {
            // A read in progress used the old choices; it is dropped and the read-again loop reads with the new ones.
            _readCts?.Cancel();
            _ = ReloadAsync();
        }
    }

    /// <summary>
    /// True when the list is fixed to something that does not exist (the album grid with no folder chosen), so a search
    /// finds nothing instead of looking in every album.
    /// </summary>
    protected virtual bool IsScopeEmpty(GalleryQuery query) => false;

    /// <summary>
    /// What a read found: the query it really used (the derived class may drop part of the request) and the screenshots
    /// in the query's order. <see cref="Context"/> is what <see cref="ReadContextAsync"/> found, for a list that has any.
    /// </summary>
    protected record ListRead(GalleryQuery Query, IReadOnlyList<LibraryScreenshot> Screenshots, ListContext? Context = null);

    /// <summary>What a list is made of, read together with every list: whether an album exists, and the albums.</summary>
    protected record ListContext(bool HasAlbums, IReadOnlyList<AlbumOption> Albums);

    /// <summary>
    /// Reads the screenshots for <paramref name="requested"/> from the library. It runs on a background thread (the
    /// database drivers finish "async" calls synchronously, so every Core call goes through Task.Run).
    /// </summary>
    protected abstract Task<ListRead> ReadAsync(GalleryQuery requested);

    /// <summary>
    /// Reads what the list is made of, on the same background thread and for every read, a search as well as the normal
    /// list, so the state of a search never depends on another page having loaded it first. Null for a list that needs
    /// nothing besides its screenshots.
    /// </summary>
    protected virtual Task<ListContext?> ReadContextAsync() => Task.FromResult<ListContext?>(null);

    /// <summary>Called while a read is applied, before the counts are set (on the UI thread, inside <see cref="IsApplying"/>).</summary>
    protected virtual void OnReadApplying(ListRead read)
    {
    }

    /// <summary>Called while a read is applied, after the counts are set and just before the list is assigned.</summary>
    protected virtual void OnReadApplied(ListRead read)
    {
    }

    protected async Task ReloadAsync()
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
        var requested = Query;
        var search = _appliedSearch;

        // A newer query or toolbar choice cancels this token; the answer is then dropped, and the loop in ReloadAsync
        // reads again with the newest choices, so an older answer never replaces a newer one.
        var cancellation = new CancellationTokenSource();
        _readCts = cancellation;
        var dropped = false;
        (ListRead Read, IReadOnlyList<ScreenshotItem> Items) result;
        try
        {
            result = await Task.Run(() => ReadListAsync(requested, search, cancellation.Token), cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            dropped = cancellation.IsCancellationRequested;
            if (ReferenceEquals(_readCts, cancellation))
            {
                _readCts = null;
            }

            cancellation.Dispose();
        }

        if (dropped)
        {
            return;
        }

        var (read, items) = result;

        Reloading?.Invoke(this, EventArgs.Empty);

        IsApplying = true;
        try
        {
            _itemsById = items.ToDictionary(item => item.Id);
            _pendingPictures.Clear();
            OnReadApplying(read);
            if (read is SearchRead found)
            {
                ShownSearchText = found.Text.Trim();
                SearchSummary = string.Format(
                    CultureInfo.CurrentCulture,
                    _strings.GetString("SearchSummaryText"),
                    items.Count,
                    (long)found.Elapsed.TotalMilliseconds);
            }

            IsSearchShown = read is SearchRead;
            _shownSearchText = (read as SearchRead)?.Text;
            Info.SearchText = _shownSearchText;
            ScreenshotCount = items.Count;
            IsListFiltered = IsFiltered(read.Query);
            _listSort = read.Query.Sort;
            OnReadApplied(read);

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

    /// <summary>
    /// What a search found: the screenshots in rank order (<see cref="Matches"/> has the same items with their scores), how
    /// long it took and the words it was for.
    /// </summary>
    private sealed record SearchRead(
        GalleryQuery Query,
        IReadOnlyList<LibraryScreenshot> Screenshots,
        TimeSpan Elapsed,
        string Text,
        IReadOnlyList<SearchResultItem> Matches)
        : ListRead(Query, Screenshots);

    // Runs on a background thread. The tiles are built completely here and assigned once, so the grid rebinds once
    // instead of once per item.
    private async Task<(ListRead, IReadOnlyList<ScreenshotItem>)> ReadListAsync(
        GalleryQuery requested,
        string? search,
        CancellationToken cancellationToken)
    {
        var found = search is null ? await ReadAsync(requested) : await ReadSearchAsync(requested, search, cancellationToken);
        if (await ReadContextAsync() is { } context)
        {
            found = found with { Context = context };
        }

        // A search result's tile carries its badge text; the formats were read on the UI thread, so this is safe here.
        IReadOnlyList<ScreenshotItem> built = found is SearchRead searched
            ? searched.Matches.Select(m => ScreenshotItem.From(m.Screenshot, _sizeFormats, _matchLabels.Label(m), _matchLabels.FormatPercent(m))).ToList()
            : found.Screenshots.Select(s => ScreenshotItem.From(s, _sizeFormats)).ToList();
        return (found, built);
    }

    // The filter and the folder or subfolder of the query narrow the search the same way they narrow the list.
    private async Task<ListRead> ReadSearchAsync(GalleryQuery requested, string text, CancellationToken cancellationToken)
    {
        if (IsScopeEmpty(requested))
        {
            return new SearchRead(requested, [], TimeSpan.Zero, text, []);
        }

        // The search's own sort (relevance, or one of the gallery's sorts inside each group), not the gallery's.
        GallerySort? sort = SearchSortIndex > 0 ? (GallerySort)(SearchSortIndex - 1) : null;
        var results = await _search.SearchAsync(
            new SearchRequest(text, requested.Text, requested.FolderId, requested.SubfolderPath, sort, (SortDirection)SearchDirectionIndex),
            cancellationToken);
        return new SearchRead(requested, results.Items.Select(i => i.Screenshot).ToList(), results.Elapsed, text, results.Items);
    }

    // Raised on the background thread after every finished screenshot.
    private void OnIndexingStatusChanged(object? sender, IndexingStatus status)
    {
        if (status.LastProcessedId is not { } id)
        {
            return;
        }

        AppLifetime.Post(_uiContext, () => OnScreenshotProcessed(id));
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

            var screenshot = await Task.Run(() => Library.GetScreenshotAsync(id));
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
