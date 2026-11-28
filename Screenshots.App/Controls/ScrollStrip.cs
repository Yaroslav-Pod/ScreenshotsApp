using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Screenshots.App.Controls;

/// <summary>
/// The page's scrollbar and its link to a <see cref="ScrollView"/>: the bar follows the view (offset, extent, viewport), and
/// moving the bar moves the view. The host's own scrollbar lies over its tiles, so the host hides it and uses this one, which
/// has a strip of its own. The strip is pointed at the view of whichever host is shown (<see cref="Attach"/>). It tells what
/// the host needs to know through events: the view moved, the thumb was pressed, the thumb was let go.
/// </summary>
internal sealed class ScrollStrip
{
    private readonly ScrollBar _bar;
    private readonly Func<double> _smallChange;
    private ScrollView? _view;

    // The flag stops the bar's ValueChanged from sending the position the strip just copied from the view back to the view.
    private bool _syncing;

    public ScrollStrip(ScrollBar bar, Func<double> smallChange)
    {
        _bar = bar;
        _smallChange = smallChange;

        // A drag on the thumb is a series of value changes; the pointer events tell when it starts and ends.
        _bar.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Bar_PointerPressed), handledEventsToo: true);
        _bar.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(Bar_PointerEnded), handledEventsToo: true);
        _bar.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(Bar_PointerEnded), handledEventsToo: true);
        _bar.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(Bar_PointerEnded), handledEventsToo: true);
    }

    /// <summary>The view the bar follows, or null before one is attached.</summary>
    public ScrollView? View => _view;

    /// <summary>True from a press on the bar until the pointer is let go: the bar's value is then the user's, not the view's.</summary>
    public bool IsDragging { get; private set; }

    /// <summary>The view moved; the bar has already been brought in step with it.</summary>
    public event EventHandler<ScrollView>? ViewChanged;

    /// <summary>The thumb or the track was pressed.</summary>
    public event EventHandler? DragStarted;

    /// <summary>The pointer was let go after <see cref="DragStarted"/>.</summary>
    public event EventHandler? DragEnded;

    /// <summary>Makes the bar follow this view, and stops following the one it followed before. The same view again does nothing.</summary>
    public void Attach(ScrollView view)
    {
        if (ReferenceEquals(view, _view))
        {
            return;
        }

        if (_view is { } previous)
        {
            previous.ViewChanged -= View_ViewChanged;
            previous.ExtentChanged -= View_ExtentChanged;
        }

        _view = view;
        view.ViewChanged += View_ViewChanged;
        view.ExtentChanged += View_ExtentChanged;
        Sync();
    }

    // Copies the ScrollView's position and sizes to the bar. While the thumb is dragged its value is the user's, not the
    // ScrollView's: the ScrollView's offset may differ a little from what was asked (the extent is an estimate).
    public void Sync()
    {
        if (_view is not { } view)
        {
            return;
        }

        _syncing = true;
        try
        {
            var maximum = Math.Max(0, view.ScrollableHeight);
            _bar.Minimum = 0;
            _bar.Maximum = maximum;
            _bar.ViewportSize = view.ViewportHeight;
            _bar.LargeChange = Math.Max(1, view.ViewportHeight);
            _bar.SmallChange = Math.Max(1, _smallChange());
            _bar.IsEnabled = maximum > 0;
            if (!IsDragging)
            {
                _bar.Value = Math.Clamp(view.VerticalOffset, 0, maximum);
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    // The bar was moved by the user (thumb, track click, arrow). Moving the ScrollView raises ViewChanged, which
    // calls Sync; that sets the same value under the flag, so nothing comes back here.
    public void OnValueChanged(RangeBaseValueChangedEventArgs e)
    {
        if (_syncing || _view is not { } view)
        {
            return;
        }

        view.ScrollTo(view.HorizontalOffset, e.NewValue, new ScrollingScrollOptions(ScrollingAnimationMode.Disabled));
    }

    private void View_ViewChanged(ScrollView sender, object args)
    {
        Sync();
        ViewChanged?.Invoke(this, sender);
    }

    private void View_ExtentChanged(ScrollView sender, object args) => Sync();

    private void Bar_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        IsDragging = true;
        DragStarted?.Invoke(this, EventArgs.Empty);
    }

    private void Bar_PointerEnded(object sender, PointerRoutedEventArgs e)
    {
        if (!IsDragging)
        {
            return;
        }

        IsDragging = false;
        DragEnded?.Invoke(this, EventArgs.Empty);
    }
}
