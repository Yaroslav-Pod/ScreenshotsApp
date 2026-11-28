using System;
using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Screenshots.App.Converters;
using Screenshots.App.Services;
using Screenshots.App.ViewModels;
using Screenshots.Core.Library;

namespace Screenshots.App.Controls;

/// <summary>
/// What a host of tiles supplies to <see cref="TileInteraction"/>: the parts of selection and lookup that depend on the
/// control that holds the tiles.
/// </summary>
/// <param name="XamlRoot">The root the tiles are in, or null before they are.</param>
/// <param name="IsSelectionLocked">True while the host replaces its list and must not hear selection changes.</param>
/// <param name="SelectTile">Makes the tile with this id the selected one in the host.</param>
/// <param name="SelectedItem">The tile the host has selected, or null.</param>
/// <param name="Open">Opens a tile (the page shows Detail).</param>
/// <param name="IsReady">True when the host can look tiles up (it is loaded and its tiles exist).</param>
/// <param name="TileElement">The element of the tile with this id, or null when it is not realized.</param>
/// <param name="FirstVisibleElement">The element of the first tile in the viewport, or null.</param>
/// <param name="ScrollTowards">One step of scrolling that brings the tile with this id nearer to the viewport; called again until the tile is realized.</param>
internal sealed record TileHost(
    Func<XamlRoot?> XamlRoot,
    Func<bool> IsSelectionLocked,
    Action<long> SelectTile,
    Func<ScreenshotItem?> SelectedItem,
    Action<ScreenshotItem> Open,
    Func<bool> IsReady,
    Func<long, UIElement?> TileElement,
    Func<UIElement?> FirstVisibleElement,
    Action<long> ScrollTowards);

/// <summary>
/// What every host of tiles does with the mouse and the keyboard: a press focuses the tile and two presses are a double
/// click, Enter opens, a tile that gets the focus is selected, and after Back from Detail the screenshot last shown there is
/// selected, scrolled into view and focused. The host (the control that holds the tiles) passes its events in and supplies
/// what depends on it (<see cref="TileHost"/>).
/// </summary>
internal sealed class TileInteraction
{
    // A tick is 50 ms. The focus is checked until it has been held for HeldTicks in a row, or MaxTicks have passed. While the
    // screenshot to show is not realized the host scrolls towards it; only from FallbackTick on, when it still is not, does a
    // visible tile get the focus instead (without being selected).
    private const int HeldTicks = 3;
    private const int MaxTicks = 30;
    private const int FallbackTick = 20;

    private readonly Func<ScreenshotListViewModel> _viewModel;
    private readonly TileHost _host;
    private readonly DoubleClickDetector _doubleClick = new();
    private readonly DispatcherQueueTimer _focusTimer;
    private int _focusAttempts;
    private int _focusHeld;

    // The tile that was given the focus without being selected (the fallback). Remembered by id, not by a flag around the call,
    // so it does not matter whether the focus event is raised during the call or after it: the event for this tile never selects.
    private long? _unselectedFocusId;

    // The screenshot to show after Back, while the focus is being put back. While it is set, the focus never changes the
    // selection: the selection is the screenshot Detail ended on, and a tile that gets the focus meanwhile (the one the
    // user opened, a visible one) must not take it.
    private long? _restoreId;
    private bool _broughtIntoView;

    public TileInteraction(DispatcherQueue dispatcher, Func<ScreenshotListViewModel> viewModel, TileHost host)
    {
        _viewModel = viewModel;
        _host = host;

        // After Back the focus is put on a tile and checked a few times: the frame and the page transition can move it
        // away once more after the first attempt.
        _focusTimer = dispatcher.CreateTimer();
        _focusTimer.Interval = TimeSpan.FromMilliseconds(50);
        _focusTimer.IsRepeating = true;
        _focusTimer.Tick += (_, _) =>
        {
            if (!AppLifetime.IsShuttingDown)
            {
                FocusTick();
            }
        };
    }

    private ScreenshotListViewModel ViewModel => _viewModel();

    /// <summary>The app is closing: the focus timer must not fire into the tree that is about to go.</summary>
    public void Stop() => _focusTimer.Stop();

    // The tile under a pointer or focus: the first ItemContainer above the element. Its Tag is the screenshot's id
    // (the template binds it); the container's DataContext is not the item.
    public static (ItemContainer Container, long Id)? FindTile(object? source)
    {
        var element = source as DependencyObject;
        while (element is not null)
        {
            if (element is ItemContainer { Tag: long id } container)
            {
                return (container, id);
            }

            element = VisualTreeHelper.GetParent(element);
        }

        return null;
    }

    // Every left press on a tile: the tile gets the keyboard focus (so Enter and the arrow keys act on it; the grid
    // itself is not a tab stop), and two presses on the same tile within the system's double-click time are a double
    // click -> Open -> ItemOpened (the page opens Detail). The distance between the presses is not checked: the
    // system's rectangle is a few pixels, too strict for a thumbnail. The container selects the tile on the first
    // press; a single click only selects. A press on nothing, or with another button, forgets the first press.
    public void OnPointerPressed(PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(null);
        if (point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed || FindTile(e.OriginalSource) is not { } tile)
        {
            _doubleClick.Reset();
            return;
        }

        tile.Container.Focus(FocusState.Pointer);

        var timeMs = (long)(point.Timestamp / 1000);
        if (_doubleClick.Press(tile.Id, timeMs, SystemDoubleClick.IntervalMs) && ViewModel.FindItem(tile.Id) is { } item)
        {
            _host.Open(item);
        }
    }

    // Arrow keys move the focus from tile to tile without selecting. The selected tile follows the focus, so the
    // accent border (the selection) shows where the keyboard is, and Enter opens that tile. Not while the focus is being
    // put back after Back: then the selection is the screenshot Detail ended on, whatever gets the focus.
    public void OnGotFocus(RoutedEventArgs e)
    {
        if (_restoreId is { } wanted)
        {
            // Debug builds only: shows in the Output window which tile took the focus while the selection was kept.
            if (FindTile(e.OriginalSource) is { } other && other.Id != wanted)
            {
                Debug.WriteLine($"Restore: focus on tile {other.Id} ignored, the screenshot to show is {wanted}");
            }

            return;
        }

        if (_host.IsSelectionLocked() || FindTile(e.OriginalSource) is not { } tile)
        {
            return;
        }

        var unselected = _unselectedFocusId == tile.Id;
        _unselectedFocusId = null;
        if (unselected || ViewModel.SelectedId == tile.Id)
        {
            return;
        }

        _host.SelectTile(tile.Id);
    }

    // Enter -> Open -> ItemOpened (the page opens Detail). The preview event reaches the host before the tile
    // that has the focus, which would otherwise use the key itself. The selected tile is opened; with none
    // selected, the tile that has the focus.
    public void OnPreviewKeyDown(KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter)
        {
            return;
        }

        var item = _host.SelectedItem()
            ?? (FindTile(e.OriginalSource) is { } tile ? ViewModel.FindItem(tile.Id) : null);
        if (item is not null)
        {
            e.Handled = true;
            _host.Open(item);
        }
    }

    /// <summary>
    /// For when the page comes back from Detail: the screenshot with this id is the one to show. It stays the selected tile
    /// (whatever gets the focus meanwhile), is scrolled to when its tile is not realized, brought into view, and gets the
    /// keyboard focus. Call <see cref="FocusTile"/> next, or this starts the timer itself.
    /// </summary>
    public void BeginRestore(long id)
    {
        _restoreId = id;
        _broughtIntoView = false;
        FocusTile();
    }

    /// <summary>
    /// Puts the keyboard focus back on a tile, for when the page comes back from Detail: the focus was lost with the page
    /// that left. It goes to the selected tile (or the first visible one) once the layout is in place.
    /// </summary>
    public void FocusTile()
    {
        _focusAttempts = 0;
        _focusHeld = 0;
        _focusTimer.Start();
    }

    // Runs every 50 ms after Back until the focus has been where it should be for HeldTicks in a row, or MaxTicks have passed.
    private void FocusTick()
    {
        _focusAttempts++;
        var inPlace = _restoreId is { } id ? RestoreStep(id) : TileHasFocus() || TryFocusTile();
        _focusHeld = inPlace ? _focusHeld + 1 : 0;
        if (_focusHeld >= HeldTicks || _focusAttempts >= MaxTicks)
        {
            _focusTimer.Stop();
            _restoreId = null;
            _unselectedFocusId = null;
        }
    }

    // One step of putting the focus back on the screenshot Detail ended on. True when its tile has the focus.
    private bool RestoreStep(long id)
    {
        if (!_host.IsReady())
        {
            return false;
        }

        // The selection is the screenshot to show, however it got lost (the grid kept its own selection while the page was away).
        if (_host.SelectedItem()?.Id != id)
        {
            _host.SelectTile(id);
        }

        if (FocusedTileId() == id)
        {
            return true;
        }

        if (_host.TileElement(id) is not { } element)
        {
            // Not realized (far away): scroll towards it; the grid realizes the tiles around the viewport. After many
            // ticks, a visible tile gets the focus so the keys work; it is not selected.
            _host.ScrollTowards(id);
            if (_focusAttempts >= FallbackTick)
            {
                TryFocusFirstVisible();
            }

            return false;
        }

        if (!_broughtIntoView)
        {
            _broughtIntoView = true;
            element.StartBringIntoView();
        }

        return element.Focus(FocusState.Keyboard) && FocusedTileId() == id;
    }

    private long? FocusedTileId() =>
        _host.XamlRoot() is { } root && FindTile(FocusManager.GetFocusedElement(root)) is { } tile ? tile.Id : null;

    private bool TileHasFocus() => FocusedTileId() is not null;

    // The selected tile gets the focus when its element exists (it does while it is near the viewport). When it is far
    // away, the first visible tile gets the focus without being selected, so the arrow keys work and the selection stays.
    private bool TryFocusTile()
    {
        if (!_host.IsReady())
        {
            return false;
        }

        var element = ViewModel.SelectedId is { } id ? _host.TileElement(id) : null;
        if (element is not null)
        {
            return element.Focus(FocusState.Keyboard) && TileHasFocus();
        }

        return TryFocusFirstVisible();
    }

    // The first visible tile gets the focus and the selection stays where it is, even if the focus event comes later.
    private bool TryFocusFirstVisible()
    {
        if (_host.FirstVisibleElement() is not { } element)
        {
            return false;
        }

        _unselectedFocusId = FindTile(element)?.Id;
        return element.Focus(FocusState.Keyboard) && TileHasFocus();
    }
}
