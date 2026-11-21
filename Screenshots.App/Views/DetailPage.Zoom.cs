using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.App.ViewModels;
using Screenshots.Core.Library;

namespace Screenshots.App.Views;

/// <summary>
/// The zoom of the Detail page. The picture sits in a ScrollView, which zooms by a factor of its content (Ctrl+wheel and
/// pinch come with it). At factor 1 the picture is at its "fit" size, which the code works out (<see cref="PictureZoom"/>)
/// and gives to the picture grid, so a small screenshot is not enlarged. The menu offers Fit and fixed levels in percent
/// of the real pixels.
/// </summary>
public sealed partial class DetailPage
{
    // The fixed levels of the menu, in percent of the picture's real pixels.
    private static readonly int[] ZoomPercents = [50, 100, 200, 400];

    private readonly ResourceLoader _strings = new();
    private readonly RadioMenuFlyoutItem _fitItem = new() { GroupName = "Zoom" };
    private readonly List<(int Percent, RadioMenuFlyoutItem Item)> _levelItems = [];

    private void InitializeZoom()
    {
        _fitItem.Text = _strings.GetString("DetailZoomFit");
        _fitItem.Click += (_, _) => ZoomToFit();
        ZoomMenu.Items.Add(_fitItem);
        ZoomMenu.Items.Add(new MenuFlyoutSeparator());
        foreach (var percent in ZoomPercents)
        {
            var item = new RadioMenuFlyoutItem
            {
                GroupName = "Zoom",
                Text = string.Format(CultureInfo.CurrentCulture, _strings.GetString("DetailZoomPercent"), percent),
            };
            var level = percent;
            item.Click += (_, _) => ZoomToPercent(level);
            _levelItems.Add((percent, item));
            ZoomMenu.Items.Add(item);
        }

        ZoomScroll.SizeChanged += (_, _) => LayoutPicture();
        ZoomScroll.ViewChanged += (_, _) => UpdateZoomState();

        // Zoomed in, the arrow keys pan the picture, which needs the keyboard focus on the ScrollView. At Fit they must
        // reach the page (previous and next), so the focus is only taken while zoomed.
        ZoomScroll.PointerPressed += (_, _) =>
        {
            if (!PictureZoom.IsFit(ZoomScroll.ZoomFactor))
            {
                ZoomScroll.Focus(FocusState.Pointer);
            }
        };

        ViewModel.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(DetailViewModel.PixelWidth):
                case nameof(DetailViewModel.PixelHeight):
                    LayoutPicture();
                    break;
                case nameof(DetailViewModel.CurrentId):
                    // Every screenshot opens at Fit.
                    ZoomToFit();
                    LayoutPicture();
                    break;
            }
        };

        UpdateZoomState();
    }

    // The fit size of the picture for the viewport as it is now, the picture's pixel width and the screen scale.
    private (double Fit, int PixelWidth, double Scale) ZoomBasis()
    {
        var scale = XamlRoot?.RasterizationScale ?? 1.0;
        var fit = PictureZoom.FitWidth(
            ZoomScroll.ActualWidth,
            ZoomScroll.ActualHeight,
            ViewModel.PixelWidth,
            ViewModel.PixelHeight,
            scale);
        return (fit, ViewModel.PixelWidth, scale);
    }

    // The host is as big as the viewport (so at factor 1 nothing scrolls), the picture grid is the fit size and centred in
    // it. Without a known pixel size the grid has no size of its own and its images stretch to the host.
    private void LayoutPicture()
    {
        var viewportWidth = ZoomScroll.ActualWidth;
        var viewportHeight = ZoomScroll.ActualHeight;
        if (viewportWidth <= 0 || viewportHeight <= 0)
        {
            return;
        }

        ZoomHost.Width = viewportWidth;
        ZoomHost.Height = viewportHeight;

        var (fit, pixelWidth, _) = ZoomBasis();
        if (fit > 0)
        {
            Picture.Width = fit;
            Picture.Height = fit * ViewModel.PixelHeight / pixelWidth;
        }
        else
        {
            Picture.ClearValue(WidthProperty);
            Picture.ClearValue(HeightProperty);
        }

        UpdateZoomState();
    }

    // A ScrollView that is not loaded yet has no content presenter to zoom; it starts at factor 1 (fit) anyway.
    private void ZoomToFit()
    {
        if (ZoomScroll.IsLoaded)
        {
            ZoomScroll.ZoomTo(1f, null, new ScrollingZoomOptions(ScrollingAnimationMode.Disabled, ScrollingSnapPointsMode.Ignore));
        }
    }

    private void ZoomToPercent(int percent)
    {
        var (fit, pixelWidth, scale) = ZoomBasis();
        var factor = PictureZoom.FactorForPercent(percent, fit, pixelWidth, scale);
        if (PictureZoom.IsAvailable(factor))
        {
            ZoomScroll.ZoomTo((float)factor, null, new ScrollingZoomOptions(ScrollingAnimationMode.Disabled, ScrollingSnapPointsMode.Ignore));
        }
    }

    // The button's text, the checked item and which levels can be chosen, from the zoom the ScrollView has now.
    private void UpdateZoomState()
    {
        var factor = ZoomScroll.ZoomFactor;
        var (fit, pixelWidth, scale) = ZoomBasis();
        var atFit = PictureZoom.IsFit(factor);

        var percent = atFit ? 0 : PictureZoom.PercentForFactor(factor, fit, pixelWidth, scale);
        ZoomLabel.Text = percent > 0
            ? string.Format(CultureInfo.CurrentCulture, _strings.GetString("DetailZoomPercent"), percent)
            : _strings.GetString("DetailZoomFit");

        _fitItem.IsChecked = atFit;
        foreach (var (level, item) in _levelItems)
        {
            var levelFactor = PictureZoom.FactorForPercent(level, fit, pixelWidth, scale);
            item.IsEnabled = PictureZoom.IsAvailable(levelFactor);
            item.IsChecked = !atFit && Math.Abs(factor - levelFactor) < 0.01;
        }

        // Back at fit the ScrollView must not keep the keyboard focus: it would take the arrow keys the page wants.
        if (atFit && XamlRoot is not null && ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), ZoomScroll))
        {
            ZoomButton.Focus(FocusState.Programmatic);
        }
    }
}
