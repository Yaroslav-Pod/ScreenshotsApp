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

namespace Screenshots.App.ViewModels;

/// <summary>
/// State and commands of the Library page. One instance lives for the whole run, so the lists
/// are still there when the page is recreated by navigation.
/// </summary>
public sealed partial class LibraryViewModel : ObservableObject
{
    private readonly LibraryService _library;
    private readonly FolderPickerService _folderPicker;
    private readonly ResourceLoader _strings = new();
    private readonly FileSizeFormats _sizeFormats;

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

    public LibraryViewModel(LibraryService library, FolderPickerService folderPicker)
    {
        _library = library;
        _folderPicker = folderPicker;
        _sizeFormats = new FileSizeFormats(
            _strings.GetString("FileSizeBytes"),
            _strings.GetString("FileSizeKilobytes"),
            _strings.GetString("FileSizeMegabytes"));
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
    });

    /// <summary>Rescans every watched folder and shows the result.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task ScanAsync() => RunBusyAsync(async () =>
    {
        var report = await Task.Run(() => _library.ScanAsync());

        await ReloadAsync();
        ShowScanReport(report);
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
                (IReadOnlyList<ScreenshotItem>)screenshotRows.Select(s => ScreenshotItem.From(s, formats)).ToList());
        });

        Folders = folders;
        Screenshots = screenshots;
        HasLoaded = true;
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
