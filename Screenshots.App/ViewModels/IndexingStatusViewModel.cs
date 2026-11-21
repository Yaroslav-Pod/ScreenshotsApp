using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.App.Services;
using Screenshots.Core.Pipeline;

namespace Screenshots.App.ViewModels;

/// <summary>
/// The status bar of the background work, with its pause button. One instance lives for the whole run and
/// must be created on the UI thread, because it posts every status update back to that thread.
/// </summary>
public sealed partial class IndexingStatusViewModel : ObservableObject
{
    // Segoe Fluent Icons: Pause and Play.
    private const string PauseGlyph = "";
    private const string PlayGlyph = "";

    private readonly ResourceLoader _strings = new();
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;
    private readonly IndexingService _indexing;
    private readonly AppSettings _settings;

    /// <summary>True while there is work left to show, or an error to report.</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; private set; }

    /// <summary>False when only the error text is shown.</summary>
    [ObservableProperty]
    public partial bool IsProgressVisible { get; private set; }

    [ObservableProperty]
    public partial double Maximum { get; private set; } = 1;

    [ObservableProperty]
    public partial double Value { get; private set; }

    [ObservableProperty]
    public partial string Text { get; private set; } = string.Empty;

    /// <summary>The icon of the pause button: Pause while running, Play while paused.</summary>
    [ObservableProperty]
    public partial string ToggleGlyph { get; private set; } = PauseGlyph;

    /// <summary>Tooltip and accessible name of the pause button.</summary>
    [ObservableProperty]
    public partial string ToggleLabel { get; private set; } = string.Empty;

    /// <summary>The words on a button that shows the pause state: Pause while running, Resume while paused.</summary>
    [ObservableProperty]
    public partial string ToggleText { get; private set; } = string.Empty;

    public IndexingStatusViewModel(IndexingService indexing, AppSettings settings)
    {
        _indexing = indexing;
        _settings = settings;
        ToggleLabel = _strings.GetString("StatusPauseLabel");
        ToggleText = _strings.GetString("SettingsPauseButton");

        indexing.StatusChanged += OnStatusChanged;
        AppLifetime.ShuttingDown += OnShuttingDown;
    }

    // Raised on the background thread; the properties belong to the UI thread.
    private void OnStatusChanged(object? sender, IndexingStatus status) =>
        AppLifetime.Post(_uiContext, () => Apply(status));

    // The app is closing: the status bar is part of the window, so it must not be updated any more.
    private void OnShuttingDown(object? sender, System.EventArgs e)
    {
        AppLifetime.ShuttingDown -= OnShuttingDown;
        _indexing.StatusChanged -= OnStatusChanged;
    }

    /// <summary>Pauses the background work, or continues it when it is paused. The choice is kept for the next start.</summary>
    [RelayCommand]
    private async Task TogglePauseAsync()
    {
        if (_indexing.IsPaused)
        {
            _settings.IndexingPaused = false;
            ShowToggle(paused: false);
            _indexing.Resume();
        }
        else
        {
            _settings.IndexingPaused = true;
            await _indexing.PauseAsync();
        }
    }

    private void Apply(IndexingStatus status)
    {
        if (status.Error is not null)
        {
            Text = string.Format(_strings.GetString("IndexingErrorText"), status.Error);
            IsProgressVisible = false;
            IsVisible = true;
            return;
        }

        ShowToggle(status.IsPaused);

        // While paused the bar stays as long as something is left to do, so the user can resume.
        var hasWork = (status.IsRunning || status.IsPaused) && status.Remaining > 0;
        if (hasWork)
        {
            Maximum = status.Total;
            Value = status.Done;
            var format = _strings.GetString(status.IsPaused ? "StatusPausedText" : "StatusProgressText");
            Text = string.Format(format, status.Done, status.Total);
        }

        IsProgressVisible = hasWork;
        IsVisible = hasWork;
    }

    private void ShowToggle(bool paused)
    {
        ToggleGlyph = paused ? PlayGlyph : PauseGlyph;
        ToggleLabel = _strings.GetString(paused ? "StatusResumeLabel" : "StatusPauseLabel");
        ToggleText = _strings.GetString(paused ? "SettingsResumeButton" : "SettingsPauseButton");
    }
}
