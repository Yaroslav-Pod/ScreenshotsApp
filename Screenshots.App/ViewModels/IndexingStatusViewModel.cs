using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.Core.Pipeline;

namespace Screenshots.App.ViewModels;

/// <summary>
/// The progress line of the background work. One instance lives for the whole run and must be
/// created on the UI thread, because it posts every status update back to that thread.
/// </summary>
public sealed partial class IndexingStatusViewModel : ObservableObject
{
    private readonly ResourceLoader _strings = new();
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;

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

    public IndexingStatusViewModel(IndexingService indexing)
    {
        indexing.StatusChanged += (_, status) =>
        {
            // Raised on the background thread; the properties belong to the UI thread.
            if (_uiContext is null)
            {
                Apply(status);
            }
            else
            {
                _uiContext.Post(_ => Apply(status), null);
            }
        };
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

        var hasWork = status.IsRunning && status.Remaining > 0;
        if (hasWork)
        {
            Maximum = status.Total;
            Value = status.Done;
            Text = string.Format(_strings.GetString("IndexingProgressText"), status.Done, status.Total);
        }

        IsProgressVisible = hasWork;
        IsVisible = hasWork;
    }
}
