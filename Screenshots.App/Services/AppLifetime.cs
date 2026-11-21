using System;
using System.Threading;
using Microsoft.UI.Dispatching;

namespace Screenshots.App.Services;

/// <summary>
/// Whether the app is closing. The window's first close request starts the shutdown: <see cref="Begin"/> sets the flag
/// and raises <see cref="ShuttingDown"/> on the UI thread, where the view models stop listening to the background work
/// and the pages stop their timers. From then on nothing may be posted to the UI thread: the helpers here drop the work
/// instead of queuing it, so no callback runs while XAML is being torn down.
/// </summary>
public static class AppLifetime
{
    private static volatile bool _isShuttingDown;

    /// <summary>True from the first close request on. Never goes back to false.</summary>
    public static bool IsShuttingDown => _isShuttingDown;

    /// <summary>Raised once, on the UI thread, by <see cref="Begin"/>. Handlers unsubscribe and stop timers; they start nothing.</summary>
    public static event EventHandler? ShuttingDown;

    /// <summary>Marks the app as closing and tells the listeners. Does nothing the second time.</summary>
    public static void Begin()
    {
        if (_isShuttingDown)
        {
            return;
        }

        _isShuttingDown = true;
        ShuttingDown?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Runs <paramref name="action"/> on the UI thread through its synchronization context (inline when there is none).
    /// Dropped when the app is closing, both now and when the posted work finally runs. Safe to call from any thread.
    /// </summary>
    public static void Post(SynchronizationContext? uiContext, Action action)
    {
        if (_isShuttingDown)
        {
            return;
        }

        if (uiContext is null)
        {
            action();
            return;
        }

        uiContext.Post(
            _ =>
            {
                if (!_isShuttingDown)
                {
                    action();
                }
            },
            null);
    }

    /// <summary>
    /// Queues <paramref name="action"/> on the dispatcher queue at the given priority. Dropped when the app is closing,
    /// both now and when the queued work finally runs.
    /// </summary>
    public static void Enqueue(DispatcherQueue queue, DispatcherQueuePriority priority, Action action)
    {
        if (_isShuttingDown)
        {
            return;
        }

        queue.TryEnqueue(
            priority,
            () =>
            {
                if (!_isShuttingDown)
                {
                    action();
                }
            });
    }
}
