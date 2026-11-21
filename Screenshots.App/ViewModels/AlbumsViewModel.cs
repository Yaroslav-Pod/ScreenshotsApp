using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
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
/// The albums (watched folders) and what is done with them: add, rescan, remove, show in Explorer. One instance lives
/// for the whole run, shared by the Albums page and the gallery's first-run button, so both see the same busy state.
/// </summary>
public sealed partial class AlbumsViewModel : ObservableObject
{
    private readonly LibraryService _library;
    private readonly IndexingService _indexing;
    private readonly FolderPickerService _folderPicker;
    private readonly ResourceLoader _strings = new();

    // Every album, whatever the name filter says. Albums is this list narrowed by the filter.
    private IReadOnlyList<AlbumNode> _allAlbums = [];

    /// <summary>True while an album is added, rescanned or removed; every command is disabled meanwhile.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadAlbumsCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(RescanAlbumCommand))]
    [NotifyCanExecuteChangedFor(nameof(RescanAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveAlbumCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>False until the first read finished, so the empty state does not flash on start.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirstRun))]
    public partial bool HasLoaded { get; private set; }

    /// <summary>The albums the name filter lets through, in the order they were added. Replaced as a whole.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNoMatch))]
    public partial IReadOnlyList<AlbumNode> Albums { get; private set; } = [];

    /// <summary>True when at least one album exists, whatever the filter says.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirstRun))]
    [NotifyPropertyChangedFor(nameof(IsNoMatch))]
    [NotifyCanExecuteChangedFor(nameof(RescanAllCommand))]
    public partial bool HasAlbums { get; private set; }

    /// <summary>The album-name filter; empty shows every album.</summary>
    [ObservableProperty]
    public partial string FilterText { get; set; } = string.Empty;

    /// <summary>The chosen album or folder inside one. Survives rereads; falls back to the first album when it is gone.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(SelectedName))]
    [NotifyPropertyChangedFor(nameof(SelectedPath))]
    public partial AlbumNode? SelectedNode { get; set; }

    [ObservableProperty]
    public partial bool IsMessageOpen { get; set; }

    [ObservableProperty]
    public partial string MessageTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Message { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial InfoBarSeverity MessageSeverity { get; private set; } = InfoBarSeverity.Informational;

    public bool HasSelection => SelectedNode is not null;

    public string SelectedName => SelectedNode?.Name ?? string.Empty;

    public string SelectedPath => SelectedNode?.Path ?? string.Empty;

    /// <summary>No album yet: the page offers to add one.</summary>
    public bool IsFirstRun => HasLoaded && !HasAlbums;

    /// <summary>There are albums, but the name filter hides all of them.</summary>
    public bool IsNoMatch => HasAlbums && Albums.Count == 0;

    /// <summary>
    /// Raised on the UI thread when the set of screenshots really changed: a folder was added, an album was removed,
    /// or a scan found new, changed or removed files. A scan that found nothing does not raise it.
    /// </summary>
    public event EventHandler? LibraryChanged;

    public AlbumsViewModel(LibraryService library, IndexingService indexing, FolderPickerService folderPicker, FolderWatcher watcher)
    {
        _library = library;
        _indexing = indexing;
        _folderPicker = folderPicker;

        // The one source of "the library changed" for the UI: this view model's own commands raise it, and so does
        // the watcher (a scan that found files come, change or go on its own).
        _watcher = watcher;
        watcher.LibraryChanged += OnWatcherEvent;
        AppLifetime.ShuttingDown += OnShuttingDown;
    }

    private readonly FolderWatcher _watcher;

    // Raised on a background thread.
    private void OnWatcherEvent(object? sender, LibraryChangedEventArgs e) =>
        AppLifetime.Post(_uiContext, OnWatcherChanged);

    // The app is closing: stop hearing the watcher, and drop the listeners of LibraryChanged (the gallery, the album grid
    // and Detail), so a command that is still finishing cannot start a reload of the lists.
    private void OnShuttingDown(object? sender, EventArgs e)
    {
        AppLifetime.ShuttingDown -= OnShuttingDown;
        _watcher.LibraryChanged -= OnWatcherEvent;
        LibraryChanged = null;
    }

    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;

    // A change that arrived while a command of this view model was running; handled when the command ends.
    private bool _changedWhileBusy;

    private void OnWatcherChanged()
    {
        if (IsBusy)
        {
            _changedWhileBusy = true;
            return;
        }

        _ = ReloadAfterWatcherAsync();
    }

    private async Task ReloadAfterWatcherAsync()
    {
        try
        {
            await ReloadAlbumsAsync();
        }
        catch (Exception ex)
        {
            // Boundary of a background event: show the failure like any other, do not throw into the UI loop.
            ShowMessage(InfoBarSeverity.Error, _strings.GetString("LibraryErrorTitle"), ex.Message);
            return;
        }

        LibraryChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool CanRun() => !IsBusy;

    partial void OnFilterTextChanged(string value) => ApplyFilter();

    /// <summary>Reads the albums, their counts and their folders from the database. Does not scan.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task LoadAlbumsAsync() => RunBusyAsync(() => ReloadAlbumsAsync());

    /// <summary>Asks for a folder, then watches it, scans it and shows the result.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task AddFolderAsync() => RunBusyAsync(async () =>
    {
        var path = await _folderPicker.PickFolderAsync();
        if (path is null)
        {
            return;
        }

        ScanReport report;
        try
        {
            // The database drivers finish "async" calls synchronously, so every Core call goes through
            // Task.Run; otherwise the window would freeze while a big folder is read.
            report = await RunWithIndexingStoppedAsync(() => Task.Run(async () =>
            {
                await _library.AddFolderAsync(path);
                return await _library.ScanAsync();
            }));
        }
        catch (FolderOverlapException ex)
        {
            // Nothing was added, so there is nothing to reload.
            ShowMessage(
                InfoBarSeverity.Warning,
                _strings.GetString("AlbumOverlapTitle"),
                string.Format(
                    CultureInfo.CurrentCulture,
                    _strings.GetString(ex.Kind == FolderOverlap.Inside ? "AlbumOverlapInside" : "AlbumOverlapContains"),
                    ex.ExistingPath));
            return;
        }

        await ReloadAlbumsAsync(select: Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
        ShowScanReport(report);

        // A new folder changes the gallery even when it holds no screenshots yet (the first-run state ends).
        LibraryChanged?.Invoke(this, EventArgs.Empty);
    });

    /// <summary>Scans one album and shows the result.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task RescanAlbumAsync(AlbumNode? album) => RunBusyAsync(async () =>
    {
        if (album is null)
        {
            return;
        }

        if (!await Task.Run(() => Directory.Exists(album.Path)))
        {
            ShowFolderMissing(album.Path);
            return;
        }

        var report = await RunWithIndexingStoppedAsync(() => Task.Run(() => _library.ScanFolderAsync(album.FolderId)));

        await ReloadAlbumsAsync();
        ShowScanReport(report);

        if (report.Added + report.Changed + report.Removed > 0)
        {
            LibraryChanged?.Invoke(this, EventArgs.Empty);
        }
    });

    private bool CanRescanAll() => !IsBusy && HasAlbums;

    /// <summary>Scans every album (the Settings page's button) and shows the result like a single rescan does.</summary>
    [RelayCommand(CanExecute = nameof(CanRescanAll))]
    private Task RescanAllAsync() => RunBusyAsync(async () =>
    {
        var report = await RunWithIndexingStoppedAsync(() => Task.Run(() => _library.ScanAsync()));

        await ReloadAlbumsAsync();
        ShowScanReport(report);

        if (report.Added + report.Changed + report.Removed > 0)
        {
            LibraryChanged?.Invoke(this, EventArgs.Empty);
        }
    });

    /// <summary>
    /// Removes the album from the library, with its screenshots, their text and search rows. Files on disk are not
    /// touched. The page asks the user first.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task RemoveAlbumAsync(AlbumNode? album) => RunBusyAsync(async () =>
    {
        if (album is null)
        {
            return;
        }

        await RunWithIndexingStoppedAsync(() => Task.Run(() => _library.RemoveFolderAsync(album.FolderId)));

        await ReloadAlbumsAsync();
        ShowMessage(
            InfoBarSeverity.Success,
            _strings.GetString("AlbumRemovedTitle"),
            string.Format(CultureInfo.CurrentCulture, _strings.GetString("AlbumRemovedMessage"), album.Name));

        // The album list changed whether or not the album held screenshots.
        LibraryChanged?.Invoke(this, EventArgs.Empty);
    });

    /// <summary>Opens Explorer on the album's folder; when the folder is gone, says so.</summary>
    [RelayCommand]
    private async Task ShowInExplorerAsync(AlbumNode? album)
    {
        if (album is null)
        {
            return;
        }

        try
        {
            if (!await Task.Run(() => Directory.Exists(album.Path)))
            {
                ShowFolderMissing(album.Path);
                return;
            }

            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{album.Path}\""))?.Dispose();
        }
        catch (Exception ex)
        {
            // Boundary of a menu click: starting a program can fail for reasons outside the app.
            ShowMessage(
                InfoBarSeverity.Error,
                _strings.GetString("LibraryErrorTitle"),
                string.Format(CultureInfo.CurrentCulture, _strings.GetString("DetailExplorerFailed"), ex.Message));
        }
    }

    // Stops the background work, runs the library call, and lets the work go on. A screenshot that disappears while a
    // stage runs on it makes that stage's database write fail and ends the loop, so removal and every scan (which can
    // remove rows for files that are gone) run while the loop is stopped. Start does nothing while paused.
    private async Task<T> RunWithIndexingStoppedAsync<T>(Func<Task<T>> work)
    {
        try
        {
            await _indexing.StopAsync();
            return await work();
        }
        finally
        {
            _indexing.Start();
        }
    }

    private async Task RunWithIndexingStoppedAsync(Func<Task> work) =>
        await RunWithIndexingStoppedAsync(async () =>
        {
            await work();
            return true;
        });

    private async Task ReloadAlbumsAsync(string? select = null)
    {
        var albums = await Task.Run(() => _library.GetAlbumsAsync());

        var expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectExpanded(_allAlbums, expanded);

        var roots = albums.Select(album => ToNode(album, expanded)).ToList();
        var previous = SelectedNode;

        // Nothing changed: keep the nodes the tree already shows, so a reload on every visit does not rebuild it.
        if (HasLoaded && AlbumNode.SameShape(_allAlbums, roots))
        {
            if (select is not null && Find(_allAlbums, select) is { } chosen)
            {
                SelectedNode = chosen;
            }

            return;
        }

        _allAlbums = roots;
        HasAlbums = roots.Count > 0;

        // The chosen path wins; then the node that was selected (or, when a folder inside an album is gone, its album);
        // then the first album. The selection is set before the list, so the page finds it when the list arrives.
        SelectedNode =
            (select is null ? null : Find(roots, select))
            ?? (previous is null ? null : Find(roots, previous.Path) ?? roots.FirstOrDefault(r => r.FolderId == previous.FolderId))
            ?? roots.FirstOrDefault();

        ApplyFilter();
        HasLoaded = true;
    }

    private void ApplyFilter() => Albums = AlbumTreeFilter.Apply(_allAlbums, FilterText);

    /// <summary>
    /// The user picked a row. While a filter is typed the tree shows copies of some nodes, so the choice is stored as
    /// the real node of the same path.
    /// </summary>
    public void SelectNode(AlbumNode node) => SelectedNode = Find(_allAlbums, node.Path) ?? node;

    /// <summary>Selects the album or folder with this path (case does not matter). Does nothing when there is none.</summary>
    public void SelectPath(string path)
    {
        if (Find(_allAlbums, path) is { } node)
        {
            SelectedNode = node;
        }
    }

    /// <summary>Every album with its folders, whatever the name filter says.</summary>
    public IReadOnlyList<AlbumNode> AllAlbums => _allAlbums;

    private static AlbumNode ToNode(LibraryAlbum album, HashSet<string> expanded)
    {
        var name = Path.GetFileName(album.Folder.Path);
        var children = album.Subfolders.Select(sub => ToNode(album.Folder.Id, sub, expanded)).ToList();
        return new AlbumNode(album.Folder.Id, name.Length > 0 ? name : album.Folder.Path, album.Folder.Path, album.ScreenshotCount, true, children)
        {
            IsExpanded = expanded.Contains(album.Folder.Path),
        };
    }

    private static AlbumNode ToNode(long folderId, LibrarySubfolder folder, HashSet<string> expanded) =>
        new(folderId, folder.Name, folder.Path, folder.ScreenshotCount, false, [.. folder.Children.Select(child => ToNode(folderId, child, expanded))])
        {
            IsExpanded = expanded.Contains(folder.Path),
        };

    private static void CollectExpanded(IEnumerable<AlbumNode> nodes, HashSet<string> expanded)
    {
        foreach (var node in nodes)
        {
            if (node.IsExpanded)
            {
                expanded.Add(node.Path);
            }

            CollectExpanded(node.Children, expanded);
        }
    }

    private static AlbumNode? Find(IEnumerable<AlbumNode> nodes, string path)
    {
        foreach (var node in nodes)
        {
            if (string.Equals(node.Path, path, StringComparison.OrdinalIgnoreCase))
            {
                return node;
            }

            if (Find(node.Children, path) is { } found)
            {
                return found;
            }
        }

        return null;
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

        if (_changedWhileBusy)
        {
            _changedWhileBusy = false;
            await ReloadAfterWatcherAsync();
        }
    }

    private void ShowScanReport(ScanReport report) => ShowMessage(
        InfoBarSeverity.Success,
        _strings.GetString("ScanDoneTitle"),
        string.Format(CultureInfo.CurrentCulture, _strings.GetString("ScanDoneMessage"), report.Added, report.Changed, report.Removed));

    private void ShowFolderMissing(string path) => ShowMessage(
        InfoBarSeverity.Warning,
        _strings.GetString("AlbumFolderMissingTitle"),
        string.Format(CultureInfo.CurrentCulture, _strings.GetString("AlbumFolderMissingMessage"), path));

    private void ShowMessage(InfoBarSeverity severity, string title, string message)
    {
        MessageSeverity = severity;
        MessageTitle = title;
        Message = message;
        IsMessageOpen = true;
    }
}
