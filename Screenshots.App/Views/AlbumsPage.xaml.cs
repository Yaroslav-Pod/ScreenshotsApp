using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.App.Services;
using Screenshots.App.ViewModels;
using Screenshots.Core.Library;

namespace Screenshots.App.Views;

/// <summary>The albums (watched folders): the list on the left, the selected album's side on the right.</summary>
public sealed partial class AlbumsPage : Page
{
    // The list column may not be wider than this share of the page, so the right side keeps room at the minimum window size.
    private const double MaxColumnShare = 0.4;

    // Dragged narrower than this the list closes; wider, it opens to at least AppSettings.AlbumsColumnMinWidth. 60% of
    // the minimum: a list narrower than this is too small to read, and the user is clearly heading for the edge.
    private const double SnapWidth = 120;

    // How long the list slides when it is opened or closed by the rail, a double click or a key. 0 turns the slide off.
    private const int SlideMs = 160;

    private readonly ResourceLoader _strings = new();
    private readonly AppSettings _settings;

    // True while the page itself changes the tree's list or selection, so the tree's SelectionChanged is not taken for the user's choice.
    private bool _syncingTree;
    private bool _active;
    private bool _dialogOpen;

    // The list column is a drawer. _closed is its state (what the user asked for); _openWidth is the width it opens to,
    // the last width it was open at, so it is never 0; _shownWidth is the width on screen right now (0 when closed,
    // anything in between while it is dragged or slides).
    private bool _closed;
    private double _openWidth;
    private double _shownWidth;

    // A drag: the width at the press, and whether the pointer moved at all (a plain click must not save the width).
    private bool _dragging;
    private bool _dragMoved;
    private double _dragStartWidth;

    // A slide: a tween of the column's width, one step per rendered frame.
    private readonly Stopwatch _slideClock = new();
    private bool _sliding;
    private double _slideFrom;
    private double _slideTo;

    public AlbumsViewModel ViewModel { get; }

    /// <summary>The screenshots of the chosen album or folder, shown on the right.</summary>
    public AlbumGridViewModel GridViewModel { get; }

    public AlbumsPage()
    {
        // Frame.Navigate creates pages with this parameterless constructor, so the shared
        // ViewModel is fetched here instead of being passed in.
        var services = ((App)Application.Current).Services;
        ViewModel = services.GetRequiredService<AlbumsViewModel>();
        GridViewModel = services.GetRequiredService<AlbumGridViewModel>();
        _settings = services.GetRequiredService<AppSettings>();

        // The frame keeps this page, so the tree keeps its scroll position and expanded folders when the user leaves.
        NavigationCacheMode = NavigationCacheMode.Required;
        InitializeComponent();

        _openWidth = _settings.AlbumsColumnWidth;
        _closed = _settings.AlbumsColumnCollapsed;
        ApplyColumn();

        // The room the list may take depends on the page's width, which is not known before the first layout.
        SizeChanged += (_, _) => ApplyColumn();
        Splitter.DragStarted += Splitter_DragStarted;
        Splitter.Dragged += Splitter_Dragged;
        Splitter.DragCompleted += Splitter_DragCompleted;
        Splitter.Nudged += Splitter_Nudged;
        Splitter.Toggled += (_, _) => SetClosed(!_closed);

        // A click on Albums in the rail while this page is shown opens or closes the list, like the side bar in VS Code.
        // The page is cached for the whole run, so one subscription is enough.
        services.GetRequiredService<MainWindow>().AlbumsRailReselected += (_, _) => SetClosed(!_closed);

        // The window is closing: a slide that is running stops rendering every frame. The column is left as it is; the
        // width is only saved when a drag or a toggle ends, so nothing is written here.
        AppLifetime.ShuttingDown += (_, _) => StopSlide();

        TileGrid.ViewModel = GridViewModel;
        TileGrid.SearchPlaceholder = _strings.GetString("AlbumGridSearchPlaceholder");
        TileGrid.Title = ViewModel.SelectedName;

        // A double click or Enter on a tile opens it.
        // Detail gets the list as it is on screen, so it can walk through it.
        TileGrid.ItemOpened += (_, id) =>
            Frame.Navigate(typeof(DetailPage), GridViewModel.CreateDetailRequest(id), new DrillInNavigationTransitionInfo());

        // The page is cached, so these run also while it is not shown (the user is on Gallery or Detail, or the watcher
        // changed the albums). The tree is only touched when the page is shown and loaded; the next visit catches up.
        Loaded += (_, _) => FlushTree();
        ViewModel.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(AlbumsViewModel.Albums):
                    FlushTree();
                    break;
                case nameof(AlbumsViewModel.SelectedNode):
                    FlushSelection();
                    TileGrid.Title = ViewModel.SelectedName;
                    break;
            }
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        // This runs before the page's Loaded; FlushTree does nothing until the page is loaded, and Loaded calls it again.
        _active = true;
        AppLifetime.Enqueue(DispatcherQueue, DispatcherQueuePriority.Low, FlushTree);

        // The albums may have changed since the page was last shown (added from the gallery's first-run button).
        ViewModel.LoadAlbumsCommand.Execute(null);
        GridViewModel.EnsureLoaded();

        // The info panel's open state is shared with the gallery, which may have changed it meanwhile.
        GridViewModel.SyncInfoOpen();

        // The tile size is shared by every grid: the one on screen decides how the pictures are decoded.
        TileGrid.ClaimBoxHeight();

        // Coming back from Detail the page is the cached one, but the keyboard focus was lost with the page that
        // left. The tile Detail ended on is selected, then the focus goes to it once the layout is in place.
        if (e.NavigationMode == NavigationMode.Back)
        {
            TileGrid.ShowViewed();
            TileGrid.FocusTile();
        }
    }

    // A part of the path at or below the album selects that folder; the parts above the album do nothing.
    private void PathBar_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Item is PathCrumb { IsSelectable: true } crumb)
        {
            ViewModel.SelectPath(crumb.Path);
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _active = false;

        // A slide that is still running would stop half way and leave the list at a width nobody chose.
        StopSlide();
        ApplyColumn();
    }

    // True while the page is the one the frame shows. The tree is not touched otherwise: a TreeView that is detached or
    // not built yet must not get a new list or selection.
    private bool TreeReady => _active && IsLoaded;

    // Gives the tree the view model's list when it does not hold it already. The list is replaced as a whole whenever it
    // is read or filtered. The decision comes from what the tree really holds, so calling this twice does nothing the
    // second time. The selection is put back in a later dispatcher turn, after the tree has built its items.
    private void FlushTree()
    {
        if (!TreeReady)
        {
            return;
        }

        var albums = ViewModel.Albums;
        if (ReferenceEquals(AlbumTree.ItemsSource, albums))
        {
            FlushSelection();
            return;
        }

        _syncingTree = true;
        try
        {
            AlbumTree.ItemsSource = albums;
        }
        finally
        {
            _syncingTree = false;
        }

        AppLifetime.Enqueue(DispatcherQueue, DispatcherQueuePriority.Low, FlushSelection);
    }

    // The tree shows the selected node when it is in the list (the name filter may hide it, and while a filter is
    // typed the tree holds copies of some nodes, so the node is found by its path). A folder inside an album is found
    // only while its parents are expanded, because the tree has no item for it before that. The view model keeps the
    // choice either way. Nothing is written when the tree already has the target selected.
    private void FlushSelection()
    {
        if (!TreeReady)
        {
            return;
        }

        // The list has not reached the tree yet; FlushTree brings it and comes back here.
        if (!ReferenceEquals(AlbumTree.ItemsSource, ViewModel.Albums))
        {
            FlushTree();
            return;
        }

        var selected = ViewModel.SelectedNode;
        var target = selected is null ? null : FindShown(ViewModel.Albums, selected.Path);
        if (ReferenceEquals(AlbumTree.SelectedItem, target))
        {
            return;
        }

        _syncingTree = true;
        try
        {
            AlbumTree.SelectedItem = target;
        }
        finally
        {
            _syncingTree = false;
        }
    }

    private static AlbumNode? FindShown(IEnumerable<AlbumNode> nodes, string path)
    {
        foreach (var node in nodes)
        {
            if (string.Equals(node.Path, path, StringComparison.OrdinalIgnoreCase))
            {
                return node;
            }

            if (node.IsExpanded && FindShown(node.Children, path) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private void AlbumTree_SelectionChanged(TreeView sender, TreeViewSelectionChangedEventArgs args)
    {
        // A cleared selection (the list was replaced) is not a choice: the view model keeps the last one.
        if (!_syncingTree && args.AddedItems.Count > 0 && args.AddedItems[0] is AlbumNode node)
        {
            ViewModel.SelectNode(node);
        }
    }

    // The widest the list may be now: the fixed limit, and not more than 40% of the page. Before the first layout the
    // page has no width yet, so only the fixed limit applies.
    private double MaxWidthNow() => ActualWidth > 0
        ? Math.Max(AppSettings.AlbumsColumnMinWidth, Math.Min(AppSettings.AlbumsColumnMaxWidth, ActualWidth * MaxColumnShare))
        : AppSettings.AlbumsColumnMaxWidth;

    // The width the list opens to: the last opened width, limited to the room the page has now. The stored width is
    // only limited when shown, so a narrow window does not overwrite the user's choice.
    private double OpenWidthNow() => Math.Clamp(_openWidth, AppSettings.AlbumsColumnMinWidth, MaxWidthNow());

    // What the list shows when the pointer asks for `raw` (the width at the press plus the distance moved). Below the
    // snap width it is closed; from there up it is at least the minimum and follows the pointer up to the maximum. One
    // rule for opening and for narrowing, so what is on screen while dragging is what stays after the button is released.
    private double WidthFor(double raw) => raw < SnapWidth
        ? 0
        : Math.Clamp(raw, AppSettings.AlbumsColumnMinWidth, MaxWidthNow());

    // Puts a width on screen: the column, and the list's visibility (a closed list leaves the tab order).
    private void ShowWidth(double width)
    {
        _shownWidth = width;
        ListColumn.Width = new GridLength(width);
        AlbumsColumn.Visibility = width > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // The state on screen, unless the user or a slide is changing it right now (a window resize then must not fight it).
    private void ApplyColumn()
    {
        if (!_dragging && !_sliding)
        {
            ShowWidth(_closed ? 0 : OpenWidthNow());
        }
    }

    // Opens or closes the list with a slide: the rail click, a double click and Enter or Space come here. The open width
    // is kept, so the next opening returns to it.
    private void SetClosed(bool closed)
    {
        _closed = closed;
        _settings.AlbumsColumnCollapsed = closed;
        SlideTo(closed ? 0 : OpenWidthNow());
    }

    // The slide is a tween of the column's width, one step per rendered frame (a GridLength cannot be animated by a
    // storyboard). The right side is laid out again at every step.
    private void SlideTo(double target)
    {
        if (SlideMs <= 0 || Math.Abs(target - _shownWidth) < 1)
        {
            StopSlide();
            ShowWidth(target);
            return;
        }

        _slideFrom = _shownWidth;
        _slideTo = target;
        _slideClock.Restart();
        if (!_sliding)
        {
            _sliding = true;
            CompositionTarget.Rendering += Slide_Rendering;
        }
    }

    private void Slide_Rendering(object? sender, object e)
    {
        var progress = Math.Min(1.0, _slideClock.Elapsed.TotalMilliseconds / SlideMs);
        var eased = 1 - Math.Pow(1 - progress, 3);
        ShowWidth(_slideFrom + ((_slideTo - _slideFrom) * eased));

        if (progress >= 1)
        {
            StopSlide();
        }
    }

    // The handler is only attached while a slide runs: it makes the UI thread render every frame.
    private void StopSlide()
    {
        if (_sliding)
        {
            _sliding = false;
            CompositionTarget.Rendering -= Slide_Rendering;
        }
    }

    // The width follows the pointer's distance from the press, so a drag past the maximum does not drift. There is no
    // animation while dragging.
    private void Splitter_DragStarted(object? sender, EventArgs e)
    {
        StopSlide();
        _dragging = true;
        _dragMoved = false;
        _dragStartWidth = _shownWidth;
    }

    private void Splitter_Dragged(object? sender, double offset)
    {
        _dragMoved = true;
        ShowWidth(WidthFor(_dragStartWidth + offset));
    }

    // Where the drag ended is the state: open at that width (which becomes the width to open to), or closed (the open
    // width stays as it was). A press without a move changes nothing.
    private void Splitter_DragCompleted(object? sender, EventArgs e)
    {
        _dragging = false;
        if (!_dragMoved)
        {
            ApplyColumn();
            return;
        }

        _closed = _shownWidth <= 0;
        _settings.AlbumsColumnCollapsed = _closed;
        if (!_closed)
        {
            _openWidth = _shownWidth;
            _settings.AlbumsColumnWidth = _openWidth;
        }
    }

    // Arrow keys step the width, Home and End jump to the minimum and the maximum (the splitter sends infinity). The
    // steps are instant and never close the list. A closed list only reacts to "wider": it opens at its last width.
    private void Splitter_Nudged(object? sender, double delta)
    {
        if (_closed)
        {
            if (delta > 0)
            {
                SetClosed(false);
            }

            return;
        }

        StopSlide();
        _openWidth = Math.Clamp(_shownWidth + delta, AppSettings.AlbumsColumnMinWidth, MaxWidthNow());
        _settings.AlbumsColumnWidth = _openWidth;
        ShowWidth(_openWidth);
    }

    // The host is clipped to its size, so the list does not spill over the splitter while the column is narrow.
    private void ListHost_SizeChanged(object sender, SizeChangedEventArgs e) =>
        ListHost.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };

    private static AlbumNode? NodeOf(object sender) => (sender as FrameworkElement)?.Tag as AlbumNode;

    private void Rescan_Click(object sender, RoutedEventArgs e) => ViewModel.RescanAlbumCommand.Execute(NodeOf(sender));

    private void ShowInExplorer_Click(object sender, RoutedEventArgs e) => ViewModel.ShowInExplorerCommand.Execute(NodeOf(sender));

    // The command runs only after the user confirms. Cancel is the default button, so Enter does not remove anything.
    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (NodeOf(sender) is not { } album || _dialogOpen)
        {
            return;
        }

        _dialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = string.Format(CultureInfo.CurrentCulture, _strings.GetString("AlbumRemoveTitle"), album.Name),
                Content = _strings.GetString("AlbumRemoveText"),
                PrimaryButtonText = _strings.GetString("AlbumRemovePrimary"),
                CloseButtonText = _strings.GetString("AlbumRemoveClose"),
                DefaultButton = ContentDialogButton.Close,
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                ViewModel.RemoveAlbumCommand.Execute(album);
            }
        }
        finally
        {
            _dialogOpen = false;
        }
    }
}
