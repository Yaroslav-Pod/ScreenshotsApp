using System;
using System.Collections.Generic;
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
/// The watched folders and the two things done with them: add a folder, scan. One instance lives for the whole run,
/// shared by the Albums page and the gallery's first-run button, so both see the same busy state and the same folders.
/// </summary>
public sealed partial class AlbumsViewModel : ObservableObject
{
    private readonly LibraryService _library;
    private readonly IndexingService _indexing;
    private readonly FolderPickerService _folderPicker;
    private readonly ResourceLoader _strings = new();

    /// <summary>True while a folder is added or a scan runs; every command is disabled meanwhile.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadFoldersCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand))]
    public partial bool IsBusy { get; private set; }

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

    public bool HasFolders => Folders.Count > 0;

    /// <summary>
    /// Raised on the UI thread when the set of screenshots really changed: a folder was added, or a scan
    /// found new, changed or removed files. A scan that found nothing does not raise it.
    /// </summary>
    public event EventHandler? LibraryChanged;

    public AlbumsViewModel(LibraryService library, IndexingService indexing, FolderPickerService folderPicker)
    {
        _library = library;
        _indexing = indexing;
        _folderPicker = folderPicker;
    }

    private bool CanRun() => !IsBusy;

    /// <summary>Shows the folders the database already knows. Does not scan.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task LoadFoldersAsync() => RunBusyAsync(ReloadFoldersAsync);

    /// <summary>Asks for a folder, then watches it, scans it and shows the result.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task AddFolderAsync() => RunBusyAsync(async () =>
    {
        var path = await _folderPicker.PickFolderAsync();
        if (path is null)
        {
            return;
        }

        // The database drivers finish "async" calls synchronously, so every Core call goes through
        // Task.Run; otherwise the window would freeze while a big folder is read.
        var report = await Task.Run(async () =>
        {
            await _library.AddFolderAsync(path);
            return await _library.ScanAsync();
        });

        await ReloadFoldersAsync();
        ShowScanReport(report);
        _indexing.Start();

        // A new folder changes the gallery even when it holds no screenshots yet (the first-run state ends).
        LibraryChanged?.Invoke(this, EventArgs.Empty);
    });

    /// <summary>Rescans every watched folder and shows the result.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task ScanAsync() => RunBusyAsync(async () =>
    {
        var report = await Task.Run(() => _library.ScanAsync());

        await ReloadFoldersAsync();
        ShowScanReport(report);
        _indexing.Start();

        if (report.Added + report.Changed + report.Removed > 0)
        {
            LibraryChanged?.Invoke(this, EventArgs.Empty);
        }
    });

    private async Task ReloadFoldersAsync()
    {
        var folders = await Task.Run(async () =>
            (IReadOnlyList<string>)(await _library.GetFoldersAsync()).Select(f => f.Path).ToList());
        Folders = folders;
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
