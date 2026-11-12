using System;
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
using Screenshots.Core.Library;
using Screenshots.Core.Pipeline;
using Windows.ApplicationModel.DataTransfer;

namespace Screenshots.App.ViewModels;

/// <summary>
/// State and commands of the Detail page for one screenshot. A new instance is made for every visit;
/// <see cref="Attach"/> starts it and <see cref="Detach"/> must be called when the page is left.
/// </summary>
public sealed partial class DetailViewModel : ObservableObject
{
    private readonly ScreenshotDetailService _details;
    private readonly IndexingService _indexing;
    private readonly ResourceLoader _strings = new();
    private readonly FileSizeFormats _sizeFormats;
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;

    private long _id;
    private bool _detached;

    // Counts loads, so the answer of an older one never overwrites a newer one.
    private int _loadNumber;

    public DetailViewModel(ScreenshotDetailService details, IndexingService indexing)
    {
        _details = details;
        _indexing = indexing;
        _sizeFormats = new FileSizeFormats(
            _strings.GetString("FileSizeBytes"),
            _strings.GetString("FileSizeKilobytes"),
            _strings.GetString("FileSizeMegabytes"));
    }

    /// <summary>True until the first answer arrives.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>The screenshot exists in the library; the page content is shown.</summary>
    [ObservableProperty]
    public partial bool IsFound { get; private set; }

    /// <summary>The id is not in the library (any more).</summary>
    [ObservableProperty]
    public partial bool IsNotFound { get; private set; }

    [ObservableProperty]
    public partial string FileName { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string FolderPath { get; private set; } = string.Empty;

    /// <summary>Size, modified date and dimensions on one line.</summary>
    [ObservableProperty]
    public partial string InfoText { get; private set; } = string.Empty;

    /// <summary>The screenshot file, or null when it is not on the disk.</summary>
    [ObservableProperty]
    public partial string? ImagePath { get; private set; }

    /// <summary>Pixel width of the image for the decoder, 0 while the metadata is not there yet.</summary>
    [ObservableProperty]
    public partial int ImageWidth { get; private set; }

    /// <summary>The small picture shown at once while the full one decodes.</summary>
    [ObservableProperty]
    public partial string? ThumbnailPath { get; private set; }

    /// <summary>True from the moment the full picture is requested until it opened or failed.</summary>
    [ObservableProperty]
    public partial bool IsImagePending { get; private set; }

    /// <summary>Why the picture cannot be shown, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImageMessage))]
    public partial string ImageMessage { get; private set; } = string.Empty;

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

    public bool HasImageMessage => ImageMessage.Length > 0;

    /// <summary>Starts showing the screenshot and follows the background work until <see cref="Detach"/>.</summary>
    public void Attach(long id)
    {
        _id = id;
        _detached = false;
        _indexing.StatusChanged += OnIndexingStatusChanged;
        IsLoading = true;
        _ = LoadAsync();
    }

    /// <summary>
    /// Stops following the background work. <see cref="IndexingService"/> lives for the whole run and holds
    /// every handler added to it, so without this the page's ViewModel would stay in memory and keep reloading.
    /// </summary>
    public void Detach()
    {
        _detached = true;
        _indexing.StatusChanged -= OnIndexingStatusChanged;
    }

    /// <summary>The picture file could not be decoded; called by the page from the image's failure event.</summary>
    public void ReportImageFailed()
    {
        IsImagePending = false;
        ImageMessage = _strings.GetString("DetailImageFailed");
    }

    /// <summary>The picture is on screen; called by the page from the image's opened event.</summary>
    public void ReportImageOpened() => IsImagePending = false;

    // Raised on the background thread after every finished screenshot.
    private void OnIndexingStatusChanged(object? sender, IndexingStatus status)
    {
        if (status.LastProcessedId != _id)
        {
            return;
        }

        if (_uiContext is null)
        {
            ReloadAfterBackgroundWork();
        }
        else
        {
            _uiContext.Post(_ => ReloadAfterBackgroundWork(), null);
        }
    }

    private void ReloadAfterBackgroundWork()
    {
        // A post made before Detach can still arrive after it.
        if (!_detached)
        {
            _ = LoadAsync();
        }
    }

    // Never throws: it runs without anyone awaiting it, so a failure is shown instead of lost.
    private async Task LoadAsync()
    {
        var number = ++_loadNumber;
        try
        {
            var id = _id;

            // The database drivers finish "async" calls synchronously, so the read goes through Task.Run.
            var (detail, fileExists) = await Task.Run(async () =>
            {
                var found = await _details.GetDetailAsync(id);
                return (found, found is not null && File.Exists(found.Screenshot.Path));
            });

            if (_detached || number != _loadNumber)
            {
                return;
            }

            Apply(detail, fileExists);
        }
        catch (Exception ex)
        {
            if (!_detached && number == _loadNumber)
            {
                ShowError(string.Format(CultureInfo.CurrentCulture, _strings.GetString("DetailLoadFailed"), ex.Message));
            }
        }
        finally
        {
            if (number == _loadNumber)
            {
                IsLoading = false;
            }
        }
    }

    private void Apply(ScreenshotDetail? detail, bool fileExists)
    {
        if (detail is null)
        {
            IsFound = false;
            IsNotFound = true;
            return;
        }

        var screenshot = detail.Screenshot;
        IsNotFound = false;
        IsFound = true;

        FileName = Path.GetFileName(screenshot.Path);
        FolderPath = Path.GetDirectoryName(screenshot.Path) ?? string.Empty;
        InfoText = BuildInfoText(screenshot);
        ThumbnailPath = screenshot.ThumbnailPath;

        // A reload keeps the same picture: the source is only replaced when the file path changes, so the
        // image is not decoded again (and the spinner not shown again) because the OCR finished.
        var imagePath = fileExists ? screenshot.Path : null;
        if (imagePath != ImagePath)
        {
            // The width goes first: the picture is built when the path changes and needs the width by then.
            ImageWidth = screenshot.Width ?? 0;
            ImagePath = imagePath;
            IsImagePending = imagePath is not null;
            ImageMessage = imagePath is null ? _strings.GetString("DetailFileMissing") : string.Empty;
        }

        LinesText = string.Join(Environment.NewLine, detail.Lines.Select(line => line.Text));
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

    private string BuildInfoText(LibraryScreenshot screenshot)
    {
        var size = _sizeFormats.Format(screenshot.Size);
        var modified = screenshot.ModifiedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

        return screenshot is { Width: { } width, Height: { } height }
            ? string.Format(
                CultureInfo.CurrentCulture,
                _strings.GetString("DetailInfoFormat"),
                size,
                modified,
                string.Format(CultureInfo.CurrentCulture, _strings.GetString("DetailDimensions"), width, height))
            : string.Format(CultureInfo.CurrentCulture, _strings.GetString("DetailInfoFormatNoDimensions"), size, modified);
    }

    [RelayCommand(CanExecute = nameof(HasText))]
    private async Task CopyTextAsync()
    {
        try
        {
            var package = new DataPackage();
            package.SetText(LinesText);
            Clipboard.SetContent(package);

            // Keeps the text on the clipboard after the app is closed.
            Clipboard.Flush();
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
            var path = ImagePath;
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
