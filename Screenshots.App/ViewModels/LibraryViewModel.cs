using System;
using System.Collections.Generic;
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

namespace Screenshots.App.ViewModels;

/// <summary>
/// State and commands of the Library page. One instance lives for the whole run, so the lists
/// are still there when the page is recreated by navigation.
/// </summary>
public sealed partial class LibraryViewModel : ObservableObject
{
    private readonly LibraryService _library;
    private readonly IndexingService _indexing;
    private readonly FolderPickerService _folderPicker;
    private readonly ResourceLoader _strings = new();
    private readonly FileSizeFormats _sizeFormats;
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;

    // The rows currently in Screenshots, so a finished thumbnail finds its row without a search.
    private Dictionary<long, ScreenshotItem> _itemsById = [];

    // Screenshots the background work finished while a read or scan was running. The list is
    // replaced at the end of those, so their thumbnails are applied afterwards.
    private readonly HashSet<long> _finishedWhileBusy = [];

    /// <summary>True while a read or scan runs; every command is disabled meanwhile.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>False until the first read finished, so the empty state does not flash on start.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool HasLoaded { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<ScreenshotItem> Screenshots { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFolders))]
    public partial IReadOnlyList<string> Folders { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsMessageOpen { get; set; }

    [ObservableProperty]
    public partial string MessageTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Message { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial InfoBarSeverity MessageSeverity { get; private set; } = InfoBarSeverity.Informational;

    public bool IsEmpty => HasLoaded && Screenshots.Count == 0;

    public bool HasFolders => Folders.Count > 0;

    public LibraryViewModel(LibraryService library, IndexingService indexing, FolderPickerService folderPicker)
    {
        _library = library;
        _indexing = indexing;
        _folderPicker = folderPicker;
        _sizeFormats = new FileSizeFormats(
            _strings.GetString("FileSizeBytes"),
            _strings.GetString("FileSizeKilobytes"),
            _strings.GetString("FileSizeMegabytes"));

        _indexing.StatusChanged += OnIndexingStatusChanged;
    }

    private bool CanRun() => !IsBusy;

    /// <summary>Shows what the database already knows. Does not scan.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task LoadAsync() => RunBusyAsync(ReloadAsync);

    /// <summary>Asks for a folder, then watches it, scans it and shows the result.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task AddFolderAsync() => RunBusyAsync(async () =>
    {
        var path = await _folderPicker.PickFolderAsync();
        if (path is null)
        {
            return;
        }

        var report = await Task.Run(async () =>
        {
            await _library.AddFolderAsync(path);
            return await _library.ScanAsync();
        });

        await ReloadAsync();
        ShowScanReport(report);
        _indexing.Start();
    });

    /// <summary>Rescans every watched folder and shows the result.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task ScanAsync() => RunBusyAsync(async () =>
    {
        var report = await Task.Run(() => _library.ScanAsync());

        await ReloadAsync();
        ShowScanReport(report);
        _indexing.Start();
    });

    // The database drivers finish "async" calls synchronously, so every Core call goes through
    // Task.Run; otherwise the window would freeze while a big folder is read.
    private async Task ReloadAsync()
    {
        var formats = _sizeFormats;

        // Both lists are built completely off the UI thread and assigned once, so the list
        // control rebinds once instead of once per item.
        var (folders, screenshots) = await Task.Run(async () =>
        {
            var folderRows = await _library.GetFoldersAsync();
            var screenshotRows = await _library.GetScreenshotsAsync();
            return (
                (IReadOnlyList<string>)folderRows.Select(f => f.Path).ToList(),
                screenshotRows.Select(s => ScreenshotItem.From(s, formats)).ToList());
        });

        Folders = folders;
        _itemsById = screenshots.ToDictionary(item => item.Id);
        Screenshots = screenshots;
        HasLoaded = true;
    }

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
        if (IsBusy)
        {
            _finishedWhileBusy.Add(id);
            return;
        }

        _ = ShowThumbnailAsync(id);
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
            item.SetThumbnail(screenshot?.ThumbnailPath);
        }
        catch (Exception ex)
        {
            // Fire-and-forget from an event: nobody awaits this, so the failure is shown instead of lost.
            ShowMessage(InfoBarSeverity.Error, _strings.GetString("LibraryErrorTitle"), ex.Message);
        }
    }

    private async Task RunBusyAsync(Func<Task> work)
    {
        IsBusy = true;
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            // Boundary of a button click: a failed folder or database read is shown to the user, not thrown into the UI loop.
            ShowMessage(InfoBarSeverity.Error, _strings.GetString("LibraryErrorTitle"), ex.Message);
        }
        finally
        {
            IsBusy = false;
        }

        foreach (var id in _finishedWhileBusy)
        {
            _ = ShowThumbnailAsync(id);
        }

        _finishedWhileBusy.Clear();
    }

    private void ShowScanReport(ScanReport report) => ShowMessage(
        InfoBarSeverity.Success,
        _strings.GetString("ScanDoneTitle"),
        string.Format(_strings.GetString("ScanDoneMessage"), report.Added, report.Changed, report.Removed));

    private void ShowMessage(InfoBarSeverity severity, string title, string message)
    {
        MessageSeverity = severity;
        MessageTitle = title;
        Message = message;
        IsMessageOpen = true;
    }
}
