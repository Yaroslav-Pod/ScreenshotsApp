using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Microsoft.UI.Dispatching;

namespace Screenshots.App.Services;

/// <summary>
/// Measures how long the UI thread is busy, for checking responsiveness by hand. A timer on the UI thread asks to
/// tick every 50 ms; the time a tick comes late is time in which the thread had no idle moment (timer ticks run
/// below idle priority, so this is an upper bound on how late a key press or a scroll could be handled). Every
/// 5 s one summary line goes to the debugger's Output window. Runs only while a debugger is attached.
/// </summary>
internal sealed class UiLagProbe
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan ReportEvery = TimeSpan.FromSeconds(5);

    private readonly List<double> _lags = [];
    private DispatcherQueueTimer? _timer;
    private long _lastTick;
    private long _windowStart;

    private UiLagProbe()
    {
    }

    /// <summary>Starts a probe on the calling (UI) thread's queue, or returns null when no debugger is attached.</summary>
    public static UiLagProbe? StartIfDebugging(DispatcherQueue queue)
    {
        if (!Debugger.IsAttached)
        {
            return null;
        }

        var probe = new UiLagProbe();
        probe._timer = queue.CreateTimer();
        probe._timer.Interval = Interval;
        probe._timer.Tick += probe.OnTick;
        probe._lastTick = probe._windowStart = Stopwatch.GetTimestamp();
        probe._timer.Start();
        return probe;
    }

    /// <summary>Stops the timer and lets it go. Safe to call more than once.</summary>
    public void Stop()
    {
        if (_timer is null)
        {
            return;
        }

        _timer.Stop();
        _timer.Tick -= OnTick;
        _timer = null;
    }

    private void OnTick(DispatcherQueueTimer sender, object args)
    {
        var now = Stopwatch.GetTimestamp();
        var late = Stopwatch.GetElapsedTime(_lastTick, now) - Interval;
        _lastTick = now;
        _lags.Add(Math.Max(0, late.TotalMilliseconds));

        if (Stopwatch.GetElapsedTime(_windowStart, now) < ReportEvery)
        {
            return;
        }

        var sorted = _lags.Order().ToList();
        var p95 = sorted[Math.Max(0, (int)Math.Ceiling(sorted.Count * 0.95) - 1)];
        Trace.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"[UiLag] {DateTime.Now:HH:mm:ss} ticks {sorted.Count}, p95 {p95:F0} ms, max {sorted[^1]:F0} ms, over 100 ms {sorted.Count(l => l > 100)}, over 250 ms {sorted.Count(l => l > 250)}"));
        _lags.Clear();
        _windowStart = now;
    }
}
