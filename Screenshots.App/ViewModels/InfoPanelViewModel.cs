using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.App.Services;
using Screenshots.Core.Library;
using Screenshots.Core.Pipeline;
using Screenshots.Core.Search;

namespace Screenshots.App.ViewModels;

/// <summary>
/// State of the Gallery's info panel: the selected screenshot's preview, recognized text and general facts. The facts
/// come from the tile's own record at once; only the text needs a read, which waits a moment and is dropped when the
/// selection moved on, so holding an arrow key does not read every tile it passes. Nothing is read while the panel is
/// closed.
/// </summary>
public sealed partial class InfoPanelViewModel : ObservableObject
{
    // How long the selection must rest before its text is read.
    private static readonly TimeSpan LoadDelay = TimeSpan.FromMilliseconds(120);

    private readonly ScreenshotDetailService _details;
    private readonly SearchService _search;
    private readonly IndexingService _indexing;
    private readonly FileSizeFormats _sizeFormats;
    private readonly Func<IReadOnlyList<AlbumOption>> _albums;
    private readonly ResourceLoader _strings = new();
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;

    private long? _selectedId;
    private bool _subscribed;
    private bool _isOpen;

    // Counts loads, so the answer of an older one never overwrites a newer one.
    private int _loadNumber;
    private CancellationTokenSource? _loadCancellation;

    public InfoPanelViewModel(
        ScreenshotDetailService details,
        SearchService search,
        IndexingService indexing,
        FileSizeFormats sizeFormats,
        Func<IReadOnlyList<AlbumOption>> albums)
    {
        _details = details;
        _search = search;
        _indexing = indexing;
        _sizeFormats = sizeFormats;
        _albums = albums;
        AppLifetime.ShuttingDown += OnShuttingDown;
    }

    // The app is closing: stop listening to the background work and give up a read that waits.
    private void OnShuttingDown(object? sender, EventArgs e)
    {
        AppLifetime.ShuttingDown -= OnShuttingDown;
        _indexing.StatusChanged -= OnIndexingStatusChanged;
        _subscribed = false;
        _loadCancellation?.Cancel();
    }

    /// <summary>True when a screenshot is selected.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool HasSelection { get; private set; }

    public bool IsEmpty => !HasSelection;

    /// <summary>The group the selected screenshot is in for the search on screen ("All words"); empty outside a search.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMatch))]
    public partial string MatchLabel { get; private set; } = string.Empty;

    /// <summary>The percent of the selected screenshot for the search on screen ("100%"); empty outside a search.</summary>
    [ObservableProperty]
    public partial string MatchPercent { get; private set; } = string.Empty;

    public bool HasMatch => MatchLabel.Length > 0;

    [ObservableProperty]
    public partial string FileName { get; private set; } = string.Empty;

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

    /// <summary>The short answer of the Text row: how many lines were read, or why there are none. Empty until it is known.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTextLabel))]
    public partial string TextLabel { get; private set; } = string.Empty;

    public bool HasTextLabel => TextLabel.Length > 0;

    /// <summary>The thumbnail file, or null while it is not made yet.</summary>
    [ObservableProperty]
    public partial string? PreviewThumbnailPath { get; private set; }

    /// <summary>The screenshot file, set only while there is no thumbnail to show.</summary>
    [ObservableProperty]
    public partial string? PreviewFallbackPath { get; private set; }

    /// <summary>Pixel width for decoding the fallback picture, 0 while unknown.</summary>
    [ObservableProperty]
    public partial int PreviewWidth { get; private set; }

    /// <summary>The recognized lines, one per row, in reading order.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasText))]
    [NotifyCanExecuteChangedFor(nameof(CopyTextCommand))]
    public partial string LinesText { get; private set; } = string.Empty;

    public bool HasText => LinesText.Length > 0;

    /// <summary>
    /// The text the panel shows, with the words of the search on screen marked. <see cref="LinesText"/> stays the plain text
    /// the copy button copies (it uses the system's line break, this one a single "\n" so a place is one char per break).
    /// </summary>
    [ObservableProperty]
    public partial DisplayedText Displayed { get; private set; } = DisplayedText.Empty;

    /// <summary>
    /// The text the list on screen was searched with (as given to the search), or null outside a search. Set by the list
    /// before it selects a tile; the next text read uses it to find the words to mark.
    /// </summary>
    public string? SearchText { get; set; }

    /// <summary>True while the text of the selected screenshot is being read for the first time.</summary>
    [ObservableProperty]
    public partial bool IsTextLoading { get; private set; }

    /// <summary>Why there is no text, as one sentence.</summary>
    [ObservableProperty]
    public partial string StateMessage { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial InfoBarSeverity StateSeverity { get; private set; } = InfoBarSeverity.Informational;

    [ObservableProperty]
    public partial bool IsStateVisible { get; private set; }

    /// <summary>"Copied" (or why copying failed) for a moment after the copy button was pressed.</summary>
    [ObservableProperty]
    public partial string CopyNote { get; private set; } = string.Empty;

    /// <summary>
    /// True while the panel is shown. Opening it reads the selected screenshot's text; closing it stops the read and
    /// stops following the background work.
    /// </summary>
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value)
            {
                return;
            }

            _isOpen = value;
            UpdateSubscription();
            if (!value)
            {
                CancelLoad();
                IsTextLoading = false;
            }
            else if (_selectedId is { } id)
            {
                StartLoad(id, showLoading: !HasText, delay: false);
            }
        }
    }

    /// <summary>
    /// Shows this screenshot, or the empty state for null. Called on the UI thread whenever the selection changes and
    /// after the list was read again (the same id then keeps the text it has while the new read runs).
    /// </summary>
    public void Select(ScreenshotItem? item)
    {
        var same = item is not null && item.Id == _selectedId;
        _selectedId = item?.Id;
        UpdateSubscription();

        if (item is null)
        {
            CancelLoad();
            HasSelection = false;
            MatchLabel = string.Empty;
            MatchPercent = string.Empty;
            IsTextLoading = false;
            ClearText();
            return;
        }

        ShowFacts(item.Source);
        MatchLabel = item.MatchLabel;
        MatchPercent = item.MatchPercentText;
        if (!same)
        {
            CancelLoad();
            ClearText();
        }

        if (_isOpen)
        {
            StartLoad(item.Id, showLoading: !same || !HasText, delay: !same);
        }
    }

    private void ShowFacts(LibraryScreenshot screenshot)
    {
        var facts = ScreenshotFacts.From(screenshot, _albums(), _sizeFormats, _strings.GetString("DetailDimensions"));
        HasSelection = true;
        FileName = facts.FileName;
        AlbumName = facts.AlbumName;
        SizeText = facts.SizeText;
        ModifiedText = facts.ModifiedText;
        CreatedText = facts.CreatedText;
        ResolutionText = facts.ResolutionText;

        // The thumbnail is shown when it exists; until then the file itself, so a fresh screenshot has a picture too.
        PreviewThumbnailPath = screenshot.ThumbnailPath;
        PreviewFallbackPath = screenshot.ThumbnailPath is null ? screenshot.Path : null;
        PreviewWidth = screenshot.Width ?? 0;
    }

    private void ClearText()
    {
        LinesText = string.Empty;
        Displayed = DisplayedText.Empty;
        TextLabel = string.Empty;
        IsStateVisible = false;
        StateMessage = string.Empty;
        CopyNote = string.Empty;
    }

    private void CancelLoad()
    {
        _loadNumber++;
        _loadCancellation?.Cancel();
        _loadCancellation = null;
    }

    // Never throws: nobody awaits it, so a failure is shown in the panel instead of lost.
    private async void StartLoad(long id, bool showLoading, bool delay)
    {
        CancelLoad();
        var number = _loadNumber;
        var cancellation = new CancellationTokenSource();
        _loadCancellation = cancellation;
        var token = cancellation.Token;
        var searchText = SearchText;
        if (showLoading)
        {
            IsTextLoading = true;
        }

        try
        {
            if (delay)
            {
                await Task.Delay(LoadDelay, token);
            }

            // The database drivers finish "async" calls synchronously, so the read goes through Task.Run. In a search the
            // words to mark are found in the same trip, for this one screenshot.
            var (detail, found) = await Task.Run(
                async () =>
                {
                    var read = await _details.GetDetailAsync(id, token);
                    var marks = searchText is null ? null : await _search.FindFoundTextAsync(searchText, id, token);
                    return (read, marks);
                },
                token);
            if (number == _loadNumber)
            {
                Apply(detail, found);
            }
        }
        catch (OperationCanceledException)
        {
            // A newer selection (or closing the panel) replaced this read.
        }
        catch (Exception ex)
        {
            if (number == _loadNumber)
            {
                ShowState(
                    string.Format(CultureInfo.CurrentCulture, _strings.GetString("DetailLoadFailed"), ex.Message),
                    InfoBarSeverity.Error,
                    string.Empty);
            }
        }
        finally
        {
            if (number == _loadNumber)
            {
                IsTextLoading = false;
            }
        }
    }

    private void Apply(ScreenshotDetail? detail, FoundText? found)
    {
        if (detail is null)
        {
            // The screenshot left the library after it was selected.
            ClearText();
            return;
        }

        ShowFacts(detail.Screenshot);
        LinesText = string.Join(Environment.NewLine, detail.Lines.Select(line => line.Text));
        Displayed = DisplayedText.From(detail.Lines, found);
        switch (detail.Text)
        {
            case TextState.Read:
                IsStateVisible = false;
                StateMessage = string.Empty;
                TextLabel = string.Format(
                    CultureInfo.CurrentCulture,
                    PluralForm.Choose(
                        detail.Lines.Count,
                        _strings.GetString("PluralRule"),
                        _strings.GetString("InfoTextReadOne"),
                        _strings.GetString("InfoTextReadFew"),
                        _strings.GetString("InfoTextReadMany")),
                    detail.Lines.Count);
                break;
            case TextState.NotReadYet:
                ShowState(_strings.GetString("DetailStateNotReadYet"), InfoBarSeverity.Informational, _strings.GetString("InfoTextNotReadYet"));
                break;
            case TextState.ModelMissing:
                ShowState(_strings.GetString("DetailStateModelMissing"), InfoBarSeverity.Warning, _strings.GetString("InfoTextModelMissing"));
                break;
            case TextState.NoTextFound:
                ShowState(_strings.GetString("DetailStateNoText"), InfoBarSeverity.Informational, _strings.GetString("InfoTextNoText"));
                break;
            default:
                ShowState(_strings.GetString("DetailStateFailed"), InfoBarSeverity.Error, _strings.GetString("InfoTextFailed"));
                break;
        }
    }

    private void ShowState(string message, InfoBarSeverity severity, string label)
    {
        LinesText = string.Empty;
        Displayed = DisplayedText.Empty;
        StateMessage = message;
        StateSeverity = severity;
        IsStateVisible = true;
        TextLabel = label;
    }

    // The text is read again when the background work finishes the selected screenshot (its OCR, or its size).
    // The subscription exists only while the panel is open and something is selected.
    private void UpdateSubscription()
    {
        var wanted = _isOpen && _selectedId is not null && !AppLifetime.IsShuttingDown;
        if (wanted == _subscribed)
        {
            return;
        }

        _subscribed = wanted;
        if (wanted)
        {
            _indexing.StatusChanged += OnIndexingStatusChanged;
        }
        else
        {
            _indexing.StatusChanged -= OnIndexingStatusChanged;
        }
    }

    // Raised on the background thread after every finished screenshot: nothing is touched here but the id.
    private void OnIndexingStatusChanged(object? sender, IndexingStatus status)
    {
        if (status.LastProcessedId is not { } id)
        {
            return;
        }

        AppLifetime.Post(_uiContext, () => ReloadAfterBackgroundWork(id));
    }

    // On the UI thread. A post made before the panel closed or the selection moved can still arrive: it is checked again.
    private void ReloadAfterBackgroundWork(long id)
    {
        if (_subscribed && _selectedId == id)
        {
            StartLoad(id, showLoading: false, delay: false);
        }
    }

    [RelayCommand(CanExecute = nameof(HasText))]
    private async Task CopyTextAsync()
    {
        try
        {
            await ClipboardText.CopyAsync(LinesText);
            CopyNote = _strings.GetString("DetailCopied");
        }
        catch (Exception ex)
        {
            // Boundary of a button click: another program may hold the clipboard; tell the user, do not crash.
            CopyNote = string.Format(CultureInfo.CurrentCulture, _strings.GetString("DetailCopyFailed"), ex.Message);
        }

        await Task.Delay(TimeSpan.FromSeconds(2));
        if (!AppLifetime.IsShuttingDown)
        {
            CopyNote = string.Empty;
        }
    }
}
