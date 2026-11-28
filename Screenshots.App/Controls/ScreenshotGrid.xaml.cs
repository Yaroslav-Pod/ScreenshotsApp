using System;
using System.Globalization;
using System.Numerics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.App.Converters;
using Screenshots.App.Services;
using Screenshots.App.ViewModels;
using Screenshots.Core.Library;

namespace Screenshots.App.Controls;

/// <summary>
/// The screenshot grid with its toolbar and info panel: justified rows of tiles, the scrollbar strip and chip, the
/// filter, sort and tile size choices, selection, double click and keys, and the panel of the selected screenshot. The
/// page around it supplies the title, what sits below the toolbar and over the grid (bars, empty states), and what
/// opening a tile does (<see cref="ItemOpened"/>).
/// </summary>
public sealed partial class ScreenshotGrid : UserControl
{
    // After the last size change, how long the page waits before the layout is asked to place the rows again.
    private static readonly TimeSpan ReflowDelay = TimeSpan.FromMilliseconds(500);

    // How long the scroll chip stays after the last scroll.
    private static readonly TimeSpan ChipDelay = TimeSpan.FromMilliseconds(1000);

    // The view counts as scrolling until it has not moved for this long.
    private static readonly TimeSpan ScrollIdleDelay = TimeSpan.FromMilliseconds(300);

    // Tiles are decoded for a box whose height is the row height in screen pixels, rounded up to this step, so the
    // pictures are reloaded only when the row height passes a step, not on every change of the slider.
    private const int BoxHeightStep = 128;

    private readonly DispatcherQueueTimer _reflowTimer;
    private readonly DispatcherQueueTimer _chipTimer;
    private readonly DispatcherQueueTimer _scrollIdleTimer;
    private readonly TileInteraction _tiles;
    private readonly ScrollStrip _strip;
    private bool _scrolling;
    private bool _reflowPending;
    private bool _refreshPending;
    private bool _watchingXamlRoot;
    private double _scrollOffset;
    private bool _ignoreSelectionChanges;

    // Where the normal list was scrolled when a search replaced it, and whether the list on screen before a read was a
    // search, so the position comes back when the search is cleared.
    private double _preSearchOffset;
    private bool _listWasSearch;

    // Enter was pressed and the search is still running: the first result gets the focus when its list arrives.
    private bool _focusFirstResult;

    private readonly ResourceLoader _strings = new();

    private ScreenshotListViewModel? _viewModel;

    public ScreenshotGrid()
    {
        InitializeComponent();

        _tiles = new TileInteraction(
            DispatcherQueue,
            () => ViewModel,
            new TileHost(
                () => XamlRoot,
                () => _ignoreSelectionChanges,
                SelectTile,
                () => Tiles.SelectedItem as ScreenshotItem,
                Open,
                () => Tiles.IsLoaded && XamlRoot is not null && Tiles.ScrollView?.Content is ItemsRepeater,
                TileElement,
                FirstVisibleTileElement,
                ScrollTowardsTile));

        _strip = new ScrollStrip(TilesScrollBar, () => TileLayout.LineHeight);

        // The tile's ItemContainer takes the press for itself, so the gesture events (Tapped, DoubleTapped) are never
        // raised and a handler attached the usual way never hears the press. This one is told about a press that was
        // already handled; the double click is worked out from the presses (Tiles_PointerPressed).
        Tiles.AddHandler(PointerPressedEvent, new PointerEventHandler(Tiles_PointerPressed), handledEventsToo: true);
        Tiles.GotFocus += (_, e) => _tiles.OnGotFocus(e);

        _reflowTimer = DispatcherQueue.CreateTimer();
        _reflowTimer.Interval = ReflowDelay;
        _reflowTimer.IsRepeating = false;

        // A timer's Tick is a callback queued on the UI thread, so each one drops out once the app is closing (a finishing
        // read can still start a timer after OnShuttingDown stopped them).
        _reflowTimer.Tick += (_, _) =>
        {
            if (!AppLifetime.IsShuttingDown)
            {
                Reflow();
            }
        };

        _chipTimer = DispatcherQueue.CreateTimer();
        _chipTimer.Interval = ChipDelay;
        _chipTimer.IsRepeating = false;
        _chipTimer.Tick += (_, _) =>
        {
            if (!AppLifetime.IsShuttingDown)
            {
                ScrollChip.Opacity = 0;
            }
        };

        _scrollIdleTimer = DispatcherQueue.CreateTimer();
        _scrollIdleTimer.Interval = ScrollIdleDelay;
        _scrollIdleTimer.IsRepeating = false;
        _scrollIdleTimer.Tick += (_, _) =>
        {
            if (!AppLifetime.IsShuttingDown)
            {
                SetScrolling(false);
            }
        };

        // What the strip reports: the view moved, and the thumb was pressed or let go.
        _strip.ViewChanged += (_, view) => ScrollView_ViewChanged(view);
        _strip.DragStarted += (_, _) =>
        {
            SetScrolling(true);
            ScrollChip.Opacity = 1;
            _chipTimer.Stop();
        };
        _strip.DragEnded += (_, _) =>
        {
            _scrollIdleTimer.Start();
            _chipTimer.Start();
        };

        AppLifetime.ShuttingDown += OnShuttingDown;

        // The scroll viewer is part of the grid's template, so it exists once the grid is loaded.
        Tiles.Loaded += (_, _) =>
        {
            HookScroll();
            UpdateBoxHeight();
            if (!_watchingXamlRoot && XamlRoot is { } root)
            {
                // The scale changes when the window moves to another screen.
                _watchingXamlRoot = true;
                root.Changed += (_, _) => UpdateBoxHeight();
            }
        };

        TileLayout.LineHeight = TileSizeSlider.Value;
        SortRelevance.Text = _strings.GetString("SearchSortRelevance");
    }

    /// <summary>
    /// The view model of the list. Set once by the page, before the control is loaded: the bindings and the
    /// subscriptions start from it.
    /// </summary>
    public ScreenshotListViewModel ViewModel
    {
        get => _viewModel!;
        set
        {
            if (_viewModel is not null)
            {
                throw new InvalidOperationException("The view model of a ScreenshotGrid is set once.");
            }

            _viewModel = value;

            // The list is replaced as a whole whenever it is read again.
            Tiles.ItemsSource = ViewModel.Items;
            SearchBox.Text = ViewModel.SearchText;
            SyncChoices();
            ViewModel.PropertyChanged += (_, e) =>
            {
                switch (e.PropertyName)
                {
                    case nameof(ScreenshotListViewModel.Items):
                        Tiles.ItemsSource = ViewModel.Items;
                        break;
                    case nameof(ScreenshotListViewModel.FilterIndex):
                    case nameof(ScreenshotListViewModel.SortIndex):
                    case nameof(ScreenshotListViewModel.DirectionIndex):
                    case nameof(ScreenshotListViewModel.SearchSortIndex):
                    case nameof(ScreenshotListViewModel.SearchDirectionIndex):
                    case nameof(ScreenshotListViewModel.IsSearchShown):
                        SyncChoices();
                        break;
                    case nameof(ScreenshotListViewModel.SearchText):
                        // Cleared by the view model (Clear search): the box follows.
                        if (SearchBox.Text != ViewModel.SearchText)
                        {
                            SearchBox.Text = ViewModel.SearchText;
                        }

                        break;
                    case nameof(ScreenshotListViewModel.IsInfoOpen):
                        // The grid got wider or narrower: the layout is asked for the rows again once it is still.
                        _reflowPending = true;
                        if (!_scrolling)
                        {
                            _reflowTimer.Start();
                        }

                        break;
                }
            };

            ViewModel.Reloading += (_, _) => RememberView();
            ViewModel.Reloaded += (_, _) => RestoreView();

            // Dimensions arrive tile by tile while the background work runs; one reflow after they stop is enough.
            ViewModel.AspectRatiosChanged += (_, _) =>
            {
                _reflowPending = true;
                if (!_scrolling)
                {
                    _reflowTimer.Start();
                }
            };
        }
    }

    /// <summary>The text beside the folder icon at the left of the toolbar. It is cut off at its column's edge.</summary>
    public string Title
    {
        get => TitleText.Text;
        set => TitleText.Text = value;
    }

    /// <summary>Replaces the search box's placeholder text (the default says what the gallery searches).</summary>
    public string SearchPlaceholder
    {
        get => SearchBox.PlaceholderText;
        set => SearchBox.PlaceholderText = value;
    }

    /// <summary>What the page shows between the toolbar and the grid (bars). It takes the full width.</summary>
    public object? BelowToolbar
    {
        get => BelowToolbarHost.Content;
        set => BelowToolbarHost.Content = value;
    }

    /// <summary>What the page shows over the grid's cell (the loading ring and the empty states).</summary>
    public object? Overlay
    {
        get => OverlayHost.Content;
        set => OverlayHost.Content = value;
    }

    /// <summary>Raised with the screenshot's id when the user opens a tile (a double click, or Enter).</summary>
    public event EventHandler<long>? ItemOpened;

    // The menus and the buttons' text show the view model's choices, also when the view model changes them (Reset filters).
    // While a search is shown the sort menu shows the search's own choices (relevance first), not the gallery's.
    private void SyncChoices()
    {
        RadioMenuFlyoutItem[] filters = [FilterAll, FilterWithText, FilterWithoutText, FilterWithErrors];
        RadioMenuFlyoutItem[] sorts = [SortModified, SortCreated, SortName, SortSize, SortAspect];
        RadioMenuFlyoutItem[] directions = [DirectionDescending, DirectionAscending];

        var searching = ViewModel.IsSearchShown;
        var sortIndex = searching ? ViewModel.SearchSortIndex - 1 : ViewModel.SortIndex;
        var directionIndex = searching ? ViewModel.SearchDirectionIndex : ViewModel.DirectionIndex;
        var byRelevance = searching && ViewModel.SearchSortIndex == 0;

        for (var i = 0; i < filters.Length; i++)
        {
            filters[i].IsChecked = i == ViewModel.FilterIndex;
        }

        SortRelevance.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
        SortRelevance.IsChecked = byRelevance;
        for (var i = 0; i < sorts.Length; i++)
        {
            sorts[i].IsChecked = i == sortIndex;
        }

        for (var i = 0; i < directions.Length; i++)
        {
            directions[i].IsChecked = i == directionIndex;
            directions[i].IsEnabled = !byRelevance;
        }

        FilterText.Text = filters[ViewModel.FilterIndex].Text;
        SortText.Text = byRelevance ? SortRelevance.Text : sorts[sortIndex].Text;
    }

    // The box's text goes to the view model, which waits for a pause in the typing. The text is compared with the view
    // model's rather than the Reason: a change the view model made itself comes back here and must not go round again.
    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_viewModel is not null && sender.Text != ViewModel.SearchText)
        {
            ViewModel.SearchText = sender.Text;
        }
    }

    // Enter (or the Find icon): search now, and move on to the first result once it is on screen.
    private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (sender.Text != ViewModel.SearchText)
        {
            ViewModel.SearchText = sender.Text;
        }

        if (ViewModel.SubmitSearch())
        {
            _focusFirstResult = true;
        }
        else
        {
            FocusFirstResult();
        }
    }

    // Esc in a box with text clears it, which brings the normal grid back. The focus stays in the box.
    private void SearchBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape && SearchBox.Text.Length > 0)
        {
            ViewModel.SearchText = string.Empty;
            e.Handled = true;
        }
    }

    private void FocusSearch_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = SearchBox.Focus(FocusState.Keyboard);
    }

    // Selects the first tile and gives it the keyboard focus (the focus is retried until the tile exists).
    private void FocusFirstResult()
    {
        if (ViewModel.Items.Count == 0)
        {
            return;
        }

        ViewModel.SelectedId = ViewModel.Items[0].Id;
        Tiles.Select(0);
        FocusTile();
    }

    private void Filter_Click(object sender, RoutedEventArgs e) =>
        ViewModel.FilterIndex = int.Parse((string)((RadioMenuFlyoutItem)sender).Tag, CultureInfo.InvariantCulture);

    // In a search the menu sets the search's own sort ("by relevance" is 0, the sorts follow); otherwise the gallery's.
    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        var index = int.Parse((string)((RadioMenuFlyoutItem)sender).Tag, CultureInfo.InvariantCulture);
        if (ViewModel.IsSearchShown)
        {
            ViewModel.SearchSortIndex = index + 1;
        }
        else
        {
            ViewModel.SortIndex = index;
        }
    }

    private void SortRelevance_Click(object sender, RoutedEventArgs e) => ViewModel.SearchSortIndex = 0;

    private void Direction_Click(object sender, RoutedEventArgs e)
    {
        var index = int.Parse((string)((RadioMenuFlyoutItem)sender).Tag, CultureInfo.InvariantCulture);
        if (ViewModel.IsSearchShown)
        {
            ViewModel.SearchDirectionIndex = index;
        }
        else
        {
            ViewModel.DirectionIndex = index;
        }
    }

    // The panel is collapsed with the focus inside it; the focus goes to the button that opens it again.
    private void InfoClose_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.IsInfoOpen = false;
        InfoToggle.Focus(FocusState.Programmatic);
    }

    // The slider sets the row height. The tiles keep their aspect ratio, so their widths follow.
    private void TileSizeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        // The slider raises its first change while the page is still being built, before the layout exists.
        if (TileLayout is not null)
        {
            TileLayout.LineHeight = e.NewValue;
            UpdateBoxHeight();
        }
    }

    // The pixel height a tile has on screen decides how large its picture is decoded (ThumbnailSource.BoxHeight).
    // The tiles already on screen load their pictures again, but not while the view is moving.
    private void UpdateBoxHeight()
    {
        var pixels = TileLayout.LineHeight * (XamlRoot?.RasterizationScale ?? 1.0);
        var height = (int)(Math.Ceiling(pixels / BoxHeightStep) * BoxHeightStep);
        if (height == ThumbnailSource.BoxHeight)
        {
            return;
        }

        ThumbnailSource.BoxHeight = height;
        if (_scrolling)
        {
            _refreshPending = true;
        }
        else
        {
            ViewModel.RefreshPictures();
        }
    }

    /// <summary>
    /// Makes this grid's tile size the one the pictures are decoded for. <see cref="ThumbnailSource.BoxHeight"/> is shared
    /// by every grid, so the page calls this whenever it is shown: the grid on screen decides. Before the grid is loaded
    /// it does nothing (the screen scale is not known yet), and the load does the same.
    /// </summary>
    public void ClaimBoxHeight()
    {
        if (Tiles.IsLoaded && XamlRoot is not null)
        {
            UpdateBoxHeight();
        }
    }

    // The title is cut off at the edge of its column: an element is not clipped to its slot by default, and the
    // text would otherwise run under the search box.
    private void TitleHost_SizeChanged(object sender, SizeChangedEventArgs e) =>
        TitleHost.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };

    // The layout asks for the ratios of the tiles in and around the viewport. A range may reach past the list's end.
    // No tile is wider than a row: a banner wider than the row is cropped (the picture fills the tile).
    private void TileLayout_ItemsInfoRequested(LinedFlowLayout sender, LinedFlowLayoutItemsInfoRequestedEventArgs args)
    {
        var items = ViewModel.Items;
        var ratios = new double[args.ItemsRangeRequestedLength];
        for (var i = 0; i < ratios.Length; i++)
        {
            var index = args.ItemsRangeStartIndex + i;
            ratios[i] = index < items.Count ? items[index].AspectRatio : ScreenshotItem.UnknownAspectRatio;
        }

        args.SetDesiredAspectRatios(ratios);
        if (Tiles.ActualWidth > 0)
        {
            args.MaxWidth = Tiles.ActualWidth;
        }
    }

    // Placing the rows again is done only when the view is still: a reflow while it moves makes the tiles jump.
    private void Reflow()
    {
        if (_scrolling)
        {
            _reflowPending = true;
            return;
        }

        _reflowPending = false;
        TileLayout.InvalidateItemsInfo();
    }

    // The grid's own scrollbar lies over the tiles, so it is switched off (scrolling by wheel, touch and keys still
    // works) and the page's scrollbar, which has a strip of its own, follows the ScrollView.
    private void HookScroll()
    {
        if (Tiles.ScrollView is { } scrollView && !ReferenceEquals(scrollView, _strip.View))
        {
            scrollView.VerticalScrollBarVisibility = ScrollingScrollBarVisibility.Hidden;
            _strip.Attach(scrollView);
        }
    }

    // The view model holds back thumbnail and size updates, and the page holds back reflows and picture reloads,
    // while this is true; the held work is done once the view has been still for ScrollIdleDelay.
    private void SetScrolling(bool scrolling)
    {
        if (!scrolling && _strip.IsDragging)
        {
            // The thumb is held still: the user has not finished.
            return;
        }

        _scrolling = scrolling;
        ViewModel.IsScrollBusy = scrolling;
        if (scrolling)
        {
            return;
        }

        if (_refreshPending)
        {
            _refreshPending = false;
            ViewModel.RefreshPictures();
        }

        if (_reflowPending)
        {
            _reflowTimer.Start();
        }
    }

    // The bar was moved by the user; the strip moves the ScrollView (the XAML names this handler).
    private void TilesScrollBar_ValueChanged(object sender, RangeBaseValueChangedEventArgs e) => _strip.OnValueChanged(e);

    // While the view moves, the chip names the group of the first tile in the viewport, sits level with the
    // scrollbar's thumb, and stays until the view stops moving (or the thumb is let go).
    // Restoring the position after a read moves the view too, but that is not the user scrolling.
    private void ScrollView_ViewChanged(ScrollView sender)
    {
        if (_ignoreSelectionChanges)
        {
            return;
        }

        SetScrolling(true);
        _scrollIdleTimer.Start();

        // The chip names the date or size group of the first visible tile, or, in a search, its group of results.
        if (ViewModel.Items.Count == 0 || !Tiles.TryGetItemIndex(0, 0, out var index))
        {
            return;
        }

        ScrollChipText.Text = ViewModel.BucketLabel(index);
        PositionChip(sender);
        ScrollChip.Opacity = 1;
        if (!_strip.IsDragging)
        {
            _chipTimer.Start();
        }
    }

    // The thumb's middle is at (offset + half the viewport) / extent of the track; the chip's middle goes there,
    // but stays inside the track. The Translation moves it without a layout pass.
    private void PositionChip(ScrollView view)
    {
        var extent = view.ExtentHeight;
        var track = TilesScrollBar.ActualHeight;
        if (extent <= 0 || track <= 0)
        {
            return;
        }

        var thumbMiddle = track * (view.VerticalOffset + (view.ViewportHeight / 2)) / extent;
        var top = Math.Clamp(thumbMiddle - (ScrollChip.ActualHeight / 2), 0, Math.Max(0, track - ScrollChip.ActualHeight));
        ScrollChip.Translation = new Vector3(0, (float)top, 0);
    }

    // A new list clears the grid's selection and scroll position. The view model keeps the selected id;
    // these two methods put the selection and the scroll offset back.
    private void RememberView()
    {
        _ignoreSelectionChanges = true;
        _scrollOffset = Tiles.ScrollView?.VerticalOffset ?? 0;
        _listWasSearch = ViewModel.IsSearchShown;
    }

    private void RestoreView()
    {
        var index = ViewModel.SelectedId is { } id ? ViewModel.IndexOf(id) : -1;
        if (index >= 0)
        {
            Tiles.Select(index);
        }
        else
        {
            Tiles.DeselectAll();
        }

        // A list of something else (another album, a new query) starts at the top.
        var reset = ViewModel.ConsumeScrollReset();
        if (reset)
        {
            _scrollOffset = 0;
        }

        // A search takes the grid at the top and remembers where the normal list was; clearing it goes back there.
        var isSearch = ViewModel.IsSearchShown;
        if (isSearch && !_listWasSearch)
        {
            _preSearchOffset = _scrollOffset;
            _scrollOffset = 0;
        }
        else if (!isSearch && _listWasSearch && !reset)
        {
            _scrollOffset = _preSearchOffset;
        }

        // The grid has not measured the new list yet, so the offset is applied after the next layout pass.
        AppLifetime.Enqueue(DispatcherQueue, DispatcherQueuePriority.Low, () =>
        {
            Tiles.ScrollView?.ScrollTo(0, _scrollOffset, new ScrollingScrollOptions(ScrollingAnimationMode.Disabled));
            _ignoreSelectionChanges = false;
        });

        // Enter in the search box asked for the first result once this list is on screen.
        if (_focusFirstResult)
        {
            _focusFirstResult = false;
            FocusFirstResult();
        }
    }

    // The app is closing: no timer may fire into the tree that is about to go.
    private void OnShuttingDown(object? sender, EventArgs e)
    {
        AppLifetime.ShuttingDown -= OnShuttingDown;
        _reflowTimer.Stop();
        _chipTimer.Stop();
        _scrollIdleTimer.Stop();
        _tiles.Stop();
    }

    private void Tiles_SelectionChanged(ItemsView sender, ItemsViewSelectionChangedEventArgs args)
    {
        if (!_ignoreSelectionChanges)
        {
            ViewModel.SelectedId = (Tiles.SelectedItem as ScreenshotItem)?.Id;
        }
    }

    // The press, the focus and Enter are worked out by TileInteraction, which every host of tiles shares.
    private void Tiles_PointerPressed(object sender, PointerRoutedEventArgs e) => _tiles.OnPointerPressed(e);

    private void Tiles_PreviewKeyDown(object sender, KeyRoutedEventArgs e) => _tiles.OnPreviewKeyDown(e);

    // The tile with this id becomes the selected one (the shared code calls this when a tile gets the focus).
    private void SelectTile(long id)
    {
        var index = ViewModel.IndexOf(id);
        if (index >= 0)
        {
            Tiles.Select(index);
        }
    }

    // The element of the tile with this id, or null when it is not realized (the shared code focuses it after Back).
    private UIElement? TileElement(long id)
    {
        var index = ViewModel.IndexOf(id);
        return index >= 0 && Tiles.ScrollView?.Content is ItemsRepeater repeater ? repeater.TryGetElement(index) : null;
    }

    private UIElement? FirstVisibleTileElement() =>
        Tiles.TryGetItemIndex(0, 0, out var first) && Tiles.ScrollView?.Content is ItemsRepeater repeater
            ? repeater.TryGetElement(first)
            : null;

    // One step towards a tile that is not realized, without animation: the grid realizes the tiles around the viewport, so the
    // tile appears once the view is near it. With nothing realized yet the position is estimated from the tile's place in the
    // list; otherwise the distance is the tiles between it and the middle of the viewport times the height one tile takes.
    private void ScrollTowardsTile(long id)
    {
        var index = ViewModel.IndexOf(id);
        if (index < 0 || Tiles.ScrollView is not { } view)
        {
            return;
        }

        var options = new ScrollingScrollOptions(ScrollingAnimationMode.Disabled);
        if (!Tiles.TryGetItemIndex(0, 0, out var first) || !Tiles.TryGetItemIndex(1, 1, out var last) || last < first)
        {
            var target = (index + 0.5) / Math.Max(1, ViewModel.Items.Count) * view.ExtentHeight;
            view.ScrollTo(view.HorizontalOffset, Math.Max(0, target - (view.ViewportHeight / 2)), options);
            return;
        }

        var heightPerTile = view.ViewportHeight / (last - first + 1);
        view.ScrollBy(0, (index - ((first + last) / 2.0)) * heightPerTile, options);
    }

    private void Open(ScreenshotItem item) => ItemOpened?.Invoke(this, item.Id);

    /// <summary>
    /// For when the page comes back from Detail (which may have ended on another screenshot than the one opened): the tile of
    /// the view model's <see cref="ScreenshotListViewModel.SelectedId"/> is selected, scrolled to even when it is far away and
    /// not realized, brought into view and given the keyboard focus. Nothing else that gets the focus meanwhile changes the
    /// selection. It works through the focus timer that <see cref="FocusTile"/> runs, so call that next.
    /// </summary>
    public void ShowViewed()
    {
        if (ViewModel.SelectedId is not { } id)
        {
            return;
        }

        var index = ViewModel.IndexOf(id);
        if (index < 0)
        {
            return;
        }

        Tiles.Select(index);
        _tiles.BeginRestore(id);
    }

    /// <summary>
    /// Puts the keyboard focus back on a tile, for when the page comes back from Detail: the focus was lost with the page
    /// that left. It goes to the selected tile (or the first visible one) once the layout is in place.
    /// </summary>
    public void FocusTile() => _tiles.FocusTile();
}
