using System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Screenshots.App.Services;
using Screenshots.App.ViewModels;

namespace Screenshots.App.Views;

/// <summary>
/// The filmstrip of the Detail page: a horizontal, virtualized row of thumbnails of the list the page was opened from.
/// The current screenshot's tile is selected and kept in view; a click on another tile shows that screenshot.
/// </summary>
public sealed partial class DetailPage
{
    // A tile and the gap after it, as the XAML sets them. The scroll offset of a tile is worked out from them, because
    // every tile is the same width.
    private const double StripTileWidth = 96;
    private const double StripSpacing = 8;

    private void InitializeFilmstrip()
    {
        Filmstrip.Loaded += (_, _) =>
        {
            // A row that scrolls sideways: the content is as wide as it needs to be, and only the sideways bar is shown.
            if (Filmstrip.ScrollView is { } scroll)
            {
                scroll.ContentOrientation = ScrollingContentOrientation.Horizontal;
                scroll.VerticalScrollBarVisibility = ScrollingScrollBarVisibility.Hidden;
                scroll.HorizontalScrollBarVisibility = ScrollingScrollBarVisibility.Auto;
            }

            ScrollStripToCurrent();
        };
        Filmstrip.SizeChanged += (_, _) => ScrollStripToCurrent();
        Filmstrip.SelectionChanged += Filmstrip_SelectionChanged;

        ViewModel.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(DetailViewModel.Strip):
                    // A new list clears the selection; the current tile is selected again.
                    Filmstrip.ItemsSource = ViewModel.Strip;
                    SelectCurrentTile();
                    break;
                case nameof(DetailViewModel.Index):
                    SelectCurrentTile();
                    break;
            }
        };
    }

    // A click selects a tile. The selection that the page itself makes (SelectCurrentTile) is of the current screenshot,
    // so it is ignored here and no loop starts.
    private void Filmstrip_SelectionChanged(ItemsView sender, ItemsViewSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem is not ScreenshotItem item || item.Id == ViewModel.CurrentId)
        {
            return;
        }

        var strip = ViewModel.Strip;
        for (var i = 0; i < strip.Count; i++)
        {
            if (strip[i].Id == item.Id)
            {
                ViewModel.GoTo(i);
                return;
            }
        }
    }

    private void SelectCurrentTile()
    {
        var index = ViewModel.Index;
        if (index >= 0 && index < ViewModel.Strip.Count)
        {
            Filmstrip.Select(index);
        }
        else
        {
            Filmstrip.DeselectAll();
        }

        ScrollStripToCurrent();
    }

    // Puts the current tile in the middle of the row (or as near as the ends allow). It runs after the layout pass: until
    // the row has been measured the ScrollView has no room to scroll in. The extent is worked out from the tile width
    // instead of read, so it is right before the tiles that are far away have been measured.
    private void ScrollStripToCurrent() =>
        AppLifetime.Enqueue(DispatcherQueue, DispatcherQueuePriority.Low, () =>
        {
            var index = ViewModel.Index;
            if (index < 0 || Filmstrip.ScrollView is not { } scroll || Filmstrip.ActualWidth <= 0)
            {
                return;
            }

            var tile = StripTileWidth + StripSpacing;
            var extent = (ViewModel.Strip.Count * tile) - StripSpacing;
            var target = (index * tile) - ((Filmstrip.ActualWidth - StripTileWidth) / 2);
            var offset = Math.Clamp(target, 0, Math.Max(0, extent - Filmstrip.ActualWidth));
            scroll.ScrollTo(offset, 0, new ScrollingScrollOptions(ScrollingAnimationMode.Disabled));
        });
}
