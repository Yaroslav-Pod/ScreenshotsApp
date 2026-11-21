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
using Screenshots.Core.Pipeline;
using Windows.ApplicationModel;

namespace Screenshots.App.ViewModels;

/// <summary>
/// What the Settings page shows besides the model card, the pause button and the rescan button (those belong to
/// <see cref="ModelViewModel"/>, <see cref="IndexingStatusViewModel"/> and <see cref="AlbumsViewModel"/>): the
/// progress of every stage, the files with errors and Retry, the theme and the footer. One instance lives for the
/// whole run; the page calls <see cref="Attach"/> when it is shown and <see cref="Detach"/> when it is left, and
/// only in between does it listen to the pipeline or read the database.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    // The page re-reads the counts at most this often while the pipeline reports progress.
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(500);

    private readonly IndexingService _indexing;
    private readonly AppSettings _settings;
    private readonly ResourceLoader _strings = new();
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;

    // Non-null while the page is shown. Cancelled by Detach, which also stops a refresh that is waiting.
    private CancellationTokenSource? _attached;
    private bool _loopRunning;
    private bool _dirty;

    // Numbers the reads, so an answer that arrives after a newer one is dropped.
    private int _readsStarted;
    private int _lastApplied;

    public SettingsViewModel(IndexingService indexing, AppSettings settings)
    {
        _indexing = indexing;
        _settings = settings;

        ThemeNames =
        [
            _strings.GetString("ThemeSystem"),
            _strings.GetString("ThemeLight"),
            _strings.GetString("ThemeDark"),
        ];
        ThemeIndex = (int)settings.Theme;

        // The window can close while the page is shown; Detach also cancels a refresh that is waiting.
        AppLifetime.ShuttingDown += (_, _) => Detach();

        var version = Package.Current.Id.Version;
        FooterText = string.Format(
            CultureInfo.CurrentCulture,
            _strings.GetString("SettingsFooterText"),
            $"{version.Major}.{version.Minor}.{version.Build}");
    }

    /// <summary>One row per stage, in the order the stages run. Replaced as a whole.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<StageRowViewModel> Stages { get; private set; } = [];

    /// <summary>Screenshots with a stage that gave up (the gallery's "With errors").</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFailures))]
    [NotifyPropertyChangedFor(nameof(FailedText))]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    public partial int FailedCount { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    public partial bool IsRetrying { get; private set; }

    [ObservableProperty]
    public partial bool IsErrorOpen { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; private set; } = string.Empty;

    /// <summary>The position of the chosen theme in <see cref="ThemeNames"/>: System, Light, Dark.</summary>
    [ObservableProperty]
    public partial int ThemeIndex { get; set; }

    public IReadOnlyList<string> ThemeNames { get; }

    public string FooterText { get; }

    public string ErrorTitle => _strings.GetString("LibraryErrorTitle");

    public bool HasFailures => FailedCount > 0;

    public string FailedText => string.Format(CultureInfo.CurrentCulture, _strings.GetString("SettingsFailedText"), FailedCount);

    partial void OnThemeIndexChanged(int value)
    {
        // The radio buttons may report -1 while they rebuild; only a real choice that differs is stored.
        if (Enum.IsDefined((AppTheme)value) && (AppTheme)value != _settings.Theme)
        {
            _settings.Theme = (AppTheme)value;
        }
    }

    /// <summary>The page is shown: listen to the pipeline and read the counts now.</summary>
    public void Attach()
    {
        if (_attached is not null)
        {
            return;
        }

        _attached = new CancellationTokenSource();
        _indexing.StatusChanged += OnStatusChanged;
        RequestRefresh();
    }

    /// <summary>The page is left: stop listening and cancel a refresh that is waiting, so nothing reads the database.</summary>
    public void Detach()
    {
        _indexing.StatusChanged -= OnStatusChanged;
        _attached?.Cancel();
        _attached = null;
        _dirty = false;

        // The old loop ends by itself (its token is cancelled); the next Attach must be able to start a new one.
        _loopRunning = false;
    }

    // Raised on a background thread.
    private void OnStatusChanged(object? sender, IndexingStatus status)
    {
        AppLifetime.Post(_uiContext, RequestRefresh);
    }

    // UI thread. A read starts at once unless one ran less than RefreshInterval ago; then it waits for that time to
    // pass. Requests that arrive meanwhile share the one trailing read, so the last state is always shown.
    private void RequestRefresh()
    {
        if (_attached is not { } session)
        {
            // Posted before Detach and arriving after it.
            return;
        }

        _dirty = true;
        if (!_loopRunning)
        {
            _ = RefreshLoopAsync(session);
        }
    }

    private async Task RefreshLoopAsync(CancellationTokenSource session)
    {
        _loopRunning = true;
        try
        {
            while (_dirty && !session.IsCancellationRequested)
            {
                _dirty = false;
                await ReadAndApplyAsync(session);
                await Task.Delay(RefreshInterval, session.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // Detach cancelled the wait.
        }
        finally
        {
            // A loop of an earlier visit must not clear the flag of the loop of this one.
            if (ReferenceEquals(_attached, session))
            {
                _loopRunning = false;
            }
        }
    }

    private async Task ReadAndApplyAsync(CancellationTokenSource session)
    {
        var number = ++_readsStarted;
        ProcessingProgress progress;
        try
        {
            // The database driver finishes "async" calls synchronously, so the read leaves the UI thread.
            progress = await Task.Run(() => _indexing.GetProgressAsync(session.Token));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            // A failed read keeps the numbers on screen; the next status tries again. Nothing is shown for it: this
            // runs in the background without a user action.
            return;
        }

        if (session.IsCancellationRequested || number < _lastApplied)
        {
            return;
        }

        _lastApplied = number;
        Stages = [.. progress.Stages.Select(stage => new StageRowViewModel(stage, _strings))];
        FailedCount = progress.FailedScreenshots;
    }

    private bool CanRetry() => HasFailures && !IsRetrying;

    /// <summary>
    /// Puts the screenshots that gave up back in the queue. While the work is paused they only wait; Resume runs them.
    /// The counts are read at once afterwards, because a paused retry raises no status.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRetry))]
    private async Task RetryAsync()
    {
        IsRetrying = true;
        IsErrorOpen = false;
        try
        {
            await Task.Run(() => _indexing.RetryFailedAsync());
            if (_attached is { } session)
            {
                await ReadAndApplyAsync(session);
            }
        }
        catch (Exception ex)
        {
            // Boundary of a button click: a database failure is shown to the user, not thrown into the UI loop.
            ErrorMessage = ex.Message;
            IsErrorOpen = true;
        }
        finally
        {
            IsRetrying = false;
        }
    }
}
