using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.App.Services;
using Screenshots.Core.Packs;

namespace Screenshots.App.ViewModels;

/// <summary>
/// State and commands of the text recognition model card on the Settings page: download, cancel and
/// import. One instance lives for the whole run, so a download keeps going while the user visits another page.
/// </summary>
public sealed partial class ModelViewModel : ObservableObject
{
    private const string ModelId = ModelCatalog.EslavRecognizer;

    private readonly ModelStore _store;
    private readonly FilePickerService _filePicker;
    private readonly ResourceLoader _strings = new();
    private CancellationTokenSource? _download;

    /// <summary>False until the first look at the models folder, so the card does not flash "missing" on start.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMissing))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(IsInstalledBadge))]
    public partial bool HasChecked { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMissing))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(IsInstalledBadge))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    public partial bool IsInstalled { get; private set; }

    /// <summary>True during a download or an import; Download and Import are disabled meanwhile.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(IsDownloadButtonVisible))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(IsInstalledBadge))]
    public partial bool IsDownloading { get; private set; }

    /// <summary>Fraction 0..1 of the running download.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial double Progress { get; private set; }

    [ObservableProperty]
    public partial bool IsMessageOpen { get; set; }

    [ObservableProperty]
    public partial string MessageTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Message { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial InfoBarSeverity MessageSeverity { get; private set; } = InfoBarSeverity.Informational;

    /// <summary>True once the models folder was checked and the model is not there; the gallery's bar uses it.</summary>
    public bool IsMissing => HasChecked && !IsInstalled;

    /// <summary>The words in the badge: Installed, Not installed, or the download's percentage. Empty before the first look.</summary>
    public string StatusText =>
        IsDownloading ? string.Format(CultureInfo.CurrentCulture, _strings.GetString("ModelStatusDownloading"), Progress.ToString("P0", CultureInfo.CurrentCulture))
        : !HasChecked ? string.Empty
        : _strings.GetString(IsInstalled ? "ModelStatusInstalled" : "ModelStatusMissing");

    /// <summary>The badge shows a check mark: the model is installed and nothing is downloading.</summary>
    public bool IsInstalledBadge => HasChecked && IsInstalled && !IsDownloading;

    public bool IsDownloadButtonVisible => !IsDownloading;

    public ModelViewModel(ModelStore store, FilePickerService filePicker)
    {
        _store = store;
        _filePicker = filePicker;

        // A download in progress is given up when the app closes; the store removes its partial file.
        AppLifetime.ShuttingDown += (_, _) => _download?.Cancel();
    }

    private bool CanStart() => !IsBusy;

    // A model that is already installed has been checked against its SHA-256, so there is nothing to download.
    private bool CanDownload() => !IsBusy && !IsInstalled;

    /// <summary>Looks at the models folder again. Skipped while an install runs, which would change it under us.</summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            // Hashes the file (about 8 MB), so it runs off the UI thread.
            IsInstalled = await Task.Run(() => _store.IsInstalled(ModelId));
        }
        catch (IOException)
        {
            // A file that cannot be read counts as not installed.
            IsInstalled = false;
        }

        HasChecked = true;
    }

    [RelayCommand(CanExecute = nameof(CanDownload))]
    private async Task DownloadAsync()
    {
        using var cancellation = new CancellationTokenSource();
        _download = cancellation;
        var token = cancellation.Token;
        IsBusy = true;
        IsDownloading = true;
        Progress = 0;
        IsMessageOpen = false;

        // Created here, on the UI thread, so its callback runs on the UI thread too. A report that arrives
        // after Cancel is ignored, otherwise the bar would jump back after it was reset.
        var progress = new Progress<double>(fraction =>
        {
            if (!token.IsCancellationRequested)
            {
                Progress = fraction;
            }
        });

        try
        {
            await Task.Run(() => _store.DownloadAsync(ModelId, progress, token));
            IsInstalled = true;
            ShowMessage(InfoBarSeverity.Success, _strings.GetString("ModelInstalledTitle"), _strings.GetString("ModelInstalledMessage"));
        }
        catch (OperationCanceledException)
        {
            // The user pressed Cancel: nothing to report, the store already removed its partial file.
        }
        catch (InvalidDataException)
        {
            ShowMessage(InfoBarSeverity.Error, _strings.GetString("ModelErrorTitle"), _strings.GetString("ModelDownloadRejected"));
        }
        catch (Exception ex)
        {
            // Boundary of a button click: a network or disk failure is shown, not thrown into the UI loop.
            ShowMessage(InfoBarSeverity.Error, _strings.GetString("ModelErrorTitle"), string.Format(_strings.GetString("ModelDownloadFailed"), ex.Message));
        }
        finally
        {
            _download = null;
            IsDownloading = false;
            IsBusy = false;
            Progress = 0;
        }
    }

    [RelayCommand(CanExecute = nameof(IsDownloading))]
    private void Cancel() => _download?.Cancel();

    /// <summary>Asks for a model file the user downloaded by hand and installs it if its SHA-256 is known.</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task ImportAsync()
    {
        IsBusy = true;
        try
        {
            var path = await _filePicker.PickFileAsync(".onnx");
            if (path is null)
            {
                return;
            }

            IsMessageOpen = false;
            var id = await Task.Run(() => _store.ImportAsync(path, CancellationToken.None));
            if (id == ModelId)
            {
                IsInstalled = true;
            }

            ShowMessage(InfoBarSeverity.Success, _strings.GetString("ModelInstalledTitle"), _strings.GetString("ModelInstalledMessage"));
        }
        catch (InvalidDataException)
        {
            ShowMessage(InfoBarSeverity.Error, _strings.GetString("ModelErrorTitle"), _strings.GetString("ModelImportRejected"));
        }
        catch (Exception ex)
        {
            // Boundary of a button click: an unreadable file is shown to the user, not thrown into the UI loop.
            ShowMessage(InfoBarSeverity.Error, _strings.GetString("ModelErrorTitle"), string.Format(_strings.GetString("ModelImportFailed"), ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ShowMessage(InfoBarSeverity severity, string title, string message)
    {
        MessageSeverity = severity;
        MessageTitle = title;
        Message = message;
        IsMessageOpen = true;
    }
}
