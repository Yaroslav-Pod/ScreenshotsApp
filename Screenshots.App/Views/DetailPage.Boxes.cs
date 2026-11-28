using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Shapes;
using Screenshots.App.ViewModels;
using Screenshots.Core.Abstractions;

namespace Screenshots.App.Views;

/// <summary>
/// The boxes round the OCR lines that have a found word. They live on a canvas the size of the picture in its own pixels
/// (inside a Viewbox), so the numbers of an OCR line are used as they are. The canvas is part of the content the ScrollView
/// zooms, so the boxes follow Fit and every zoom level; only the line width needs care, because a pixel-space line gets
/// thinner when the picture is shown smaller and thicker when it is zoomed.
/// </summary>
public sealed partial class DetailPage
{
    // The width of a box line on the screen, in DIPs.
    private const double LineWidth = 2;

    private void InitializeBoxes()
    {
        ViewModel.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(DetailViewModel.MatchBoxes):
                case nameof(DetailViewModel.PixelWidth):
                case nameof(DetailViewModel.PixelHeight):
                    RebuildBoxes();
                    break;
            }
        };

        Picture.SizeChanged += (_, _) => UpdateBoxLines();
        ZoomScroll.ViewChanged += (_, _) => UpdateBoxLines();
    }

    // One rectangle per box. Without a known picture size there is no pixel space to put them in.
    private void RebuildBoxes()
    {
        BoxCanvas.Children.Clear();

        var width = ViewModel.PixelWidth;
        var height = ViewModel.PixelHeight;
        if (width <= 0 || height <= 0 || ViewModel.MatchBoxes.Count == 0)
        {
            return;
        }

        BoxCanvas.Width = width;
        BoxCanvas.Height = height;
        foreach (PixelRect box in ViewModel.MatchBoxes)
        {
            var rectangle = new Rectangle { Width = box.Width, Height = box.Height };

            // A binding to the hidden rectangle's fill, so the colour changes with the theme.
            rectangle.SetBinding(Shape.StrokeProperty, new Binding { Source = BoxBrushSource, Path = new PropertyPath(nameof(Shape.Fill)) });
            Canvas.SetLeft(rectangle, box.X);
            Canvas.SetTop(rectangle, box.Y);
            BoxCanvas.Children.Add(rectangle);
        }

        UpdateBoxLines();
    }

    // One screen pixel of the picture is (picture width / pixel width) times the zoom DIPs; the line is made that much
    // thicker or thinner in pixel space, so it is LineWidth on the screen at any size.
    private void UpdateBoxLines()
    {
        var width = ViewModel.PixelWidth;
        if (width <= 0 || BoxCanvas.Children.Count == 0 || Picture.ActualWidth <= 0)
        {
            return;
        }

        var scale = Picture.ActualWidth / width * ZoomScroll.ZoomFactor;
        if (scale <= 0)
        {
            return;
        }

        var thickness = LineWidth / scale;
        foreach (var child in BoxCanvas.Children)
        {
            ((Rectangle)child).StrokeThickness = thickness;
        }
    }
}
