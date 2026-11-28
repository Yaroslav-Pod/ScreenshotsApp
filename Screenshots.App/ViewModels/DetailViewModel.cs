using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.App.Services;
using Screenshots.Core.Abstractions;
using Screenshots.Core.Library;
using Screenshots.Core.Pipeline;
using Screenshots.Core.Search;

namespace Screenshots.App.ViewModels;

/// <summary>
/// State and commands of the Detail page. It shows one screenshot of the list the page was opened from and walks that
/// list (previous, next, a click in the filmstrip) without leaving the page. A new instance is made for every visit;
/// <see cref="Attach"/> starts it and <see cref="Detach"/> must be called when the page is left.
/// </summary>
public sealed partial class DetailViewModel : ObservableObject
{
    // How long a screenshot must stay shown before its full picture is decoded, so holding an arrow key does not
    // decode every screenshot it passes. The thumbnail and the facts show at once.
    private static readonly TimeSpan PictureDelay = TimeSpan.FromMilliseconds(150);

    private readonly ScreenshotDetailService _details;
    private readonly IndexingService _indexing;
    private readonly LibraryService _library;
    private readonly SearchService _search;
    private readonly AlbumsViewModel _albumsViewModel;
    private readonly AppSettings _settings;
    private readonly ResourceLoader _strings = new();
    private readonly FileSizeFormats _sizeFormats;
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;

    // The list the page was opened from: the tiles as given, the walk through their ids, and the ids that left the
    // library since (they stay in the tiles but are skipped everywhere).
    private DetailRequest? _request;
    private IReadOnlyList<ScreenshotItem> _allItems = [];
    private Dictionary<long, ScreenshotItem> _itemsById = [];
    private ScreenshotCursor _cursor = new([], 0);
    private readonly HashSet<long> _removed = [];
    private IReadOnlyList<AlbumOption> _albums = [];

    // What the list was searched with, or null for a normal list; the words to mark in each text are found with it.
    private string? _searchText;

    // The screenshot shown, as last read. Null while nothing is shown.
    private LibraryScreenshot? _current;

    // The id shown; the background thread reads it, so it is kept apart from the cursor.
    private long _id;

    // +1 after next, -1 after previous: where to go on when the target turns out not to exist any more. 0 otherwise.
    private int _direction;
    private bool _detached;

    // Count loads and switches, so the answer of an older one never overwrites a newer one.
    private int _loadNumber;
    private int _switchNumber;

    public DetailViewModel(
        ScreenshotDetailService details,
        IndexingService indexing,
        LibraryService library,
        SearchService search,
        AlbumsViewModel albums,
        AppSettings settings)
    {
        _details = details;
        _indexing = indexing;
        _library = library;
        _search = search;
        _albumsViewModel = albums;
        _settings = settings;
        _sizeFormats = new FileSizeFormats(
            _strings.GetString("FileSizeBytes"),
            _strings.GetString("FileSizeKilobytes"),
            _strings.GetString("FileSizeMegabytes"));
    }

    /// <summary>A screenshot is shown (the page content is visible).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanZoom))]
    [NotifyPropertyChangedFor(nameof(IsPanelVisible))]
    public partial bool IsFound { get; private set; }

    /// <summary>The current screenshot is not in the library (any more).</summary>
    [ObservableProperty]
    public partial bool IsNotFound { get; private set; }

    [ObservableProperty]
    public partial string FileName { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string FolderPath { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAlbum))]
    public partial string AlbumName { get; private set; } = string.Empty;

    public bool HasAlbum => AlbumName.Length > 0;

    [ObservableProperty]
    public partial string SizeText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResolution))]
    public partial string ResolutionText { get; private set; } = string.Empty;

    public bool HasResolution => ResolutionText.Length > 0;

    [ObservableProperty]
    public partial string CreatedText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ModifiedText { get; private set; } = string.Empty;

    /// <summary>"3 / 24": the place among the screenshots still there. Empty while the current one is gone.</summary>
    [ObservableProperty]
    public partial string PositionText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviousCommand))]
    public partial bool CanGoPrevious { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    public partial bool CanGoNext { get; private set; }

    /// <summary>The screenshots of the list that are still there, in order: what the filmstrip shows. Replaced as a whole.</summary>
    public IReadOnlyList<ScreenshotItem> Strip { get; private set; } = [];

    /// <summary>The index of the current screenshot in <see cref="Strip"/>, or -1 while it is gone.</summary>
    [ObservableProperty]
    public partial int Index { get; private set; } = -1;

    /// <summary>The id of the screenshot shown now. The page listens to it to start every screenshot at Fit.</summary>
    [ObservableProperty]
    public partial long CurrentId { get; private set; }

    /// <summary>The screenshot file, or null while it is not requested yet or is not on the disk.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanZoom))]
    public partial string? ImagePath { get; private set; }

    /// <summary>Pixel width for the decoder, 0 while the metadata is not there yet. Set together with <see cref="ImagePath"/>.</summary>
    [ObservableProperty]
    public partial int ImageWidth { get; private set; }

    /// <summary>Pixel width of the screenshot from the metadata, 0 while unknown. The page sizes the picture with it.</summary>
    [ObservableProperty]
    public partial int PixelWidth { get; private set; }

    /// <summary>Pixel height of the screenshot from the metadata, 0 while unknown.</summary>
    [ObservableProperty]
    public partial int PixelHeight { get; private set; }

    /// <summary>The small picture shown at once while the full one decodes.</summary>
    [ObservableProperty]
    public partial string? ThumbnailPath { get; private set; }

    /// <summary>True from the moment the screenshot is shown until its full picture opened or failed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanZoom))]
    public partial bool IsImagePending { get; private set; }

    /// <summary>Why the picture cannot be shown, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImageMessage))]
    [NotifyPropertyChangedFor(nameof(CanZoom))]
    public partial string ImageMessage { get; private set; } = string.Empty;

    /// <summary>The full picture is on screen, so zooming means something.</summary>
    public bool CanZoom => IsFound && ImagePath is not null && !IsImagePending && ImageMessage.Length == 0;

    /// <summary>The recognized lines, one per row, in reading order.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasText))]
    [NotifyCanExecuteChangedFor(nameof(CopyTextCommand))]
    public partial string LinesText { get; private set; } = string.Empty;

    /// <summary>Why there is no text (or nothing when there is), as one sentence.</summary>
    [ObservableProperty]
    public partial string StateMessage { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial InfoBarSeverity StateSeverity { get; private set; } = InfoBarSeverity.Informational;

    [ObservableProperty]
    public partial bool IsStateVisible { get; private set; }

    /// <summary>"Copied" for a moment after the text was copied.</summary>
    [ObservableProperty]
    public partial string CopyNote { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsErrorOpen { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; private set; } = string.Empty;

    public bool HasText => LinesText.Length > 0;

    /// <summary>
    /// The text the panel shows, with the words of the search marked. <see cref="LinesText"/> stays the plain text the copy
    /// command copies (it uses the system's line break, this one a single "\n" so a place is one char per break).
    /// </summary>
    [ObservableProperty]
    public partial DisplayedText Displayed { get; private set; } = DisplayedText.Empty;

    /// <summary>
    /// The boxes of the OCR lines that have a found word, in pixels of the original image (the space of
    /// <see cref="PixelWidth"/> and <see cref="PixelHeight"/>). Empty outside a search and while the text is not read.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<PixelRect> MatchBoxes { get; private set; } = [];

    /// <summary>The group the shown screenshot is in for the search the list was made with ("All words"); empty outside a search.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMatch))]
    public partial string MatchLabel { get; private set; } = string.Empty;

    /// <summary>The percent of the shown screenshot for that search ("100%"); empty outside a search.</summary>
    [ObservableProperty]
    public partial string MatchPercent { get; private set; } = string.Empty;

    public bool HasMatch => MatchLabel.Length > 0;

    public bool HasImageMessage => ImageMessage.Length > 0;

    /// <summary>The user's choice to show the right panel; kept across restarts, apart from the gallery's panel.</summary>
    public bool IsPanelOpen
    {
        get => _settings.DetailPanelOpen;
        set
        {
            if (_settings.DetailPanelOpen == value)
            {
                return;
            }

            _settings.DetailPanelOpen = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsPanelVisible));
        }
    }

    /// <summary>The panel is open and there is a screenshot to describe.</summary>
    public bool IsPanelVisible => IsPanelOpen && IsFound;

    /// <summary>
    /// Starts showing the screenshot the request names and follows the background work and the library until
    /// <see cref="Detach"/>. Without a request there is nothing to show but the "not in the library" message.
    /// </summary>
    public void Attach(DetailRequest? request)
    {
        _request = request;
        _searchText = request?.SearchText;
        _detached = false;
        _albums = request?.Albums ?? [];
        _allItems = request?.Items ?? [];
        _itemsById = new Dictionary<long, ScreenshotItem>(_allItems.Count);
        foreach (var item in _allItems)
        {
            _itemsById.TryAdd(item.Id, item);
        }

        _removed.Clear();
        _cursor = new ScreenshotCursor([.. _allItems.Select(item => item.Id)], request?.OpenedId ?? 0);

        _indexing.StatusChanged += OnIndexingStatusChanged;
        _albumsViewModel.LibraryChanged += OnLibraryChanged;
        AppLifetime.ShuttingDown += OnShuttingDown;

        RebuildStrip();
        Show(delayPicture: false);
    }

    /// <summary>
    /// Stops following the background work and the library, and tells the list which screenshot was shown last.
    /// <see cref="IndexingService"/> lives for the whole run and holds every handler added to it, so without this the
    /// page's ViewModel would stay in memory and keep reloading.
    /// </summary>
    public void Detach()
    {
        StopFollowing();

        _request?.Viewed(_cursor.Current);
        _request = null;
    }

    private void StopFollowing()
    {
        _detached = true;
        _indexing.StatusChanged -= OnIndexingStatusChanged;
        _albumsViewModel.LibraryChanged -= OnLibraryChanged;
        AppLifetime.ShuttingDown -= OnShuttingDown;
    }

    // The app is closing while the page is shown: stop following, but do not tell the list which screenshot was seen
    // (that would move the grid's selection while the window goes away).
    private void OnShuttingDown(object? sender, EventArgs e) => StopFollowing();

    /// <summary>Shows the screenshot at this place of <see cref="Strip"/>; called by the page when a filmstrip tile is chosen.</summary>
    public void GoTo(int index)
    {
        if (index < 0 || index >= Strip.Count || index == Index)
        {
            return;
        }

        _direction = index > Index ? 1 : -1;
        if (_cursor.MoveTo(Strip[index].Id))
        {
            Show(delayPicture: true);
        }
    }

    /// <summary>The picture file could not be decoded; called by the page from the image's failure event.</summary>
    public void ReportImageFailed()
    {
        IsImagePending = false;
        ImageMessage = _strings.GetString("DetailImageFailed");
    }

    /// <summary>The picture is on screen; called by the page from the image's opened event.</summary>
    public void ReportImageOpened() => IsImagePending = false;

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private void Previous()
    {
        _direction = -1;
        if (_cursor.Previous())
        {
            Show(delayPicture: true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void Next()
    {
        _direction = 1;
        if (_cursor.Next())
        {
            Show(delayPicture: true);
        }
    }

    // Shows the cursor's screenshot: the facts and the thumbnail from its tile at once, the full picture after a short
    // rest, the text when its read comes back.
    private void Show(bool delayPicture)
    {
        var number = ++_switchNumber;
        _id = _cursor.Current;
        CurrentId = _id;
        UpdateNavigation();

        LinesText = string.Empty;
        Displayed = DisplayedText.Empty;
        MatchBoxes = [];
        MatchLabel = string.Empty;
        MatchPercent = string.Empty;
        StateMessage = string.Empty;
        IsStateVisible = false;
        CopyNote = string.Empty;
        ImageMessage = string.Empty;
        ImageWidth = 0;
        ImagePath = null;

        if (_cursor.IsCurrentGone || !_itemsById.TryGetValue(_cursor.Current, out var item))
        {
            ShowNotFound();
            return;
        }

        MatchLabel = item.MatchLabel;
        MatchPercent = item.MatchPercentText;
        IsNotFound = false;
        IsFound = true;
        IsImagePending = true;
        ShowFacts(item.Source);
        _ = ShowPictureAsync(number, delayPicture);
        _ = LoadAsync();
    }

    private void ShowNotFound()
    {
        IsFound = false;
        IsNotFound = true;
        IsImagePending = false;
        ImagePath = null;
        _current = null;
    }

    private void ShowFacts(LibraryScreenshot screenshot)
    {
        _current = screenshot;
        var facts = ScreenshotFacts.From(screenshot, _albums, _sizeFormats, _strings.GetString("DetailDimensions"));
        FileName = facts.FileName;
        AlbumName = facts.AlbumName;
        FolderPath = facts.FolderPath;
        SizeText = facts.SizeText;
        ResolutionText = facts.ResolutionText;
        CreatedText = facts.CreatedText;
        ModifiedText = facts.ModifiedText;
        ThumbnailPath = screenshot.ThumbnailPath;
        PixelWidth = screenshot.Width ?? 0;
        PixelHeight = screenshot.Height ?? 0;
    }

    // Asks for the full picture once the screenshot has stayed shown for the delay and the file is on the disk. The
    // width goes first: the picture is built when the path changes and needs the width by then.
    private async Task ShowPictureAsync(int number, bool delay)
    {
        if (delay)
        {
            await Task.Delay(PictureDelay);
        }

        if (_detached || number != _switchNumber || _current?.Path is not { } path)
        {
            return;
        }

        var exists = await Task.Run(() => File.Exists(path));
        if (_detached || number != _switchNumber)
        {
            return;
        }

        if (exists)
        {
            ImageWidth = PixelWidth;
            ImagePath = path;
        }
        else
        {
            IsImagePending = false;
            ImageMessage = _strings.GetString("DetailFileMissing");
        }
    }

    private void UpdateNavigation()
    {
        PositionText = _cursor.IsCurrentGone
            ? string.Empty
            : string.Format(CultureInfo.CurrentCulture, _strings.GetString("DetailPositionText"), _cursor.Position, _cursor.Count);
        CanGoPrevious = _cursor.HasPrevious;
        CanGoNext = _cursor.HasNext;
        Index = _cursor.IsCurrentGone ? -1 : _cursor.Position - 1;
    }

    private void RebuildStrip()
    {
        Strip = [.. _allItems.Where(item => !_removed.Contains(item.Id))];
        OnPropertyChanged(nameof(Strip));
    }

    // These ids left the library: skipped by previous and next, and gone from the filmstrip and the position.
    private void RemoveFromList(IReadOnlyCollection<long> ids)
    {
        _removed.UnionWith(ids);
        _cursor.Remove(ids);
        RebuildStrip();
        UpdateNavigation();
    }

    // Raised on the background thread after every finished screenshot.
    private void OnIndexingStatusChanged(object? sender, IndexingStatus status)
    {
        if (status.LastProcessedId != _id)
        {
            return;
        }

        AppLifetime.Post(_uiContext, ReloadAfterBackgroundWork);
    }

    private void ReloadAfterBackgroundWork()
    {
        // A post made before Detach can still arrive after it.
        if (!_detached && !_cursor.IsCurrentGone)
        {
            _ = LoadAsync();
        }
    }

    // Raised on the UI thread when an album was added or removed or a scan found changes.
    private void OnLibraryChanged(object? sender, EventArgs e)
    {
        if (!_detached)
        {
            _ = DropRemovedAsync();
        }
    }

    // Asks the library which screenshots of the list are still there, in one read, and drops the others.
    private async Task DropRemovedAsync()
    {
        try
        {
            long[] ids = [.. _allItems.Select(item => item.Id).Where(id => !_removed.Contains(id))];
            if (ids.Length == 0)
            {
                return;
            }

            // The database drivers finish "async" calls synchronously, so the read goes through Task.Run.
            var found = await Task.Run(() => _library.GetExistingIdsAsync(ids));
            if (_detached)
            {
                return;
            }

            var gone = ids.Where(id => !found.Contains(id)).ToList();
            if (gone.Count == 0)
            {
                return;
            }

            var currentWasThere = !_cursor.IsCurrentGone;
            RemoveFromList(gone);
            if (currentWasThere && _cursor.IsCurrentGone)
            {
                ShowNotFound();
            }
        }
        catch (Exception ex)
        {
            // Fire-and-forget from an event: nobody awaits this, so the failure is shown instead of lost.
            if (!_detached)
            {
                ShowError(string.Format(CultureInfo.CurrentCulture, _strings.GetString("DetailLoadFailed"), ex.Message));
            }
        }
    }

    // Never throws: it runs without anyone awaiting it, so a failure is shown instead of lost.
    private async Task LoadAsync()
    {
        var number = ++_loadNumber;
        try
        {
            var id = _id;
            var searchText = _searchText;

            // The database drivers finish "async" calls synchronously, so the read goes through Task.Run. In a search the
            // words to mark are found in the same trip, for this one screenshot.
            var (detail, found) = await Task.Run(async () =>
            {
                var read = await _details.GetDetailAsync(id);
                var marks = searchText is null ? null : await _search.FindFoundTextAsync(searchText, id);
                return (read, marks);
            });

            if (_detached || number != _loadNumber)
            {
                return;
            }

            Apply(id, detail, found);
        }
        catch (Exception ex)
        {
            if (!_detached && number == _loadNumber)
            {
                ShowError(string.Format(CultureInfo.CurrentCulture, _strings.GetString("DetailLoadFailed"), ex.Message));
            }
        }
    }

    private void Apply(long id, ScreenshotDetail? detail, FoundText? found)
    {
        if (detail is null)
        {
            ContinueWalkAfterMissing(id);
            return;
        }

        _direction = 0;
        IsNotFound = false;
        IsFound = true;
        ShowFacts(detail.Screenshot);

        LinesText = string.Join(Environment.NewLine, detail.Lines.Select(line => line.Text));
        Displayed = DisplayedText.From(detail.Lines, found);
        MatchBoxes = BoxesOf(detail, found);
        StateMessage = detail.Text switch
        {
            TextState.NotReadYet => _strings.GetString("DetailStateNotReadYet"),
            TextState.ModelMissing => _strings.GetString("DetailStateModelMissing"),
            TextState.NoTextFound => _strings.GetString("DetailStateNoText"),
            TextState.Failed => _strings.GetString("DetailStateFailed"),
            _ => string.Empty,
        };
        StateSeverity = detail.Text switch
        {
            TextState.ModelMissing => InfoBarSeverity.Warning,
            TextState.Failed => InfoBarSeverity.Error,
            _ => InfoBarSeverity.Informational,
        };
        IsStateVisible = detail.Text != TextState.Read;
    }

    // The boxes of the lines with a found word. The found text and the detail are two reads; when the lines changed between
    // them (a new OCR result), the line numbers of one do not fit the other, so no box is drawn rather than one on the wrong line.
    private static IReadOnlyList<PixelRect> BoxesOf(ScreenshotDetail detail, FoundText? found)
    {
        if (found is null || found.Text != string.Join('\n', detail.Lines.Select(line => line.Text)))
        {
            return [];
        }

        return [.. found.Lines.Select(line => detail.Lines[line].Box)];
    }

    // The screenshot is not in the library any more. When the user was walking, the walk goes on in the same direction;
    // otherwise (opened, or reloaded) the "not in the library" message shows.
    private void ContinueWalkAfterMissing(long id)
    {
        RemoveFromList([id]);

        var moved = _direction switch
        {
            > 0 => _cursor.Next(),
            < 0 => _cursor.Previous(),
            _ => false,
        };

        if (moved)
        {
            Show(delayPicture: true);
        }
        else
        {
            _direction = 0;
            ShowNotFound();
        }
    }

    [RelayCommand(CanExecute = nameof(HasText))]
    private async Task CopyTextAsync()
    {
        try
        {
            await ClipboardText.CopyAsync(LinesText);
        }
        catch (Exception ex)
        {
            // Boundary of a button click: another program may hold the clipboard; tell the user, do not crash.
            ShowError(string.Format(CultureInfo.CurrentCulture, _strings.GetString("DetailCopyFailed"), ex.Message));
            return;
        }

        CopyNote = _strings.GetString("DetailCopied");
        await Task.Delay(TimeSpan.FromSeconds(2));
        if (!_detached)
        {
            CopyNote = string.Empty;
        }
    }

    /// <summary>Opens Explorer with the file selected; when the file is gone, with its folder.</summary>
    [RelayCommand]
    private void ShowInExplorer()
    {
        try
        {
            var path = _current?.Path;
            string arguments;
            if (path is not null && File.Exists(path))
            {
                arguments = $"/select,\"{path}\"";
            }
            else if (Directory.Exists(FolderPath))
            {
                arguments = $"\"{FolderPath}\"";
            }
            else
            {
                ImageMessage = _strings.GetString("DetailFileMissing");
                return;
            }

            Process.Start(new ProcessStartInfo("explorer.exe", arguments))?.Dispose();
        }
        catch (Exception ex)
        {
            // Boundary of a button click: starting a program can fail for reasons outside the app.
            ShowError(string.Format(CultureInfo.CurrentCulture, _strings.GetString("DetailExplorerFailed"), ex.Message));
        }
    }

    private void ShowError(string message)
    {
        ErrorMessage = message;
        IsErrorOpen = true;
    }
}
