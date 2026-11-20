using System;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Screenshots.App.Services;
using Screenshots.Core.Library;
using Windows.System;

namespace Screenshots.App.Controls;

/// <summary>
/// A bar between two columns that the user drags to resize one of them. It only reports what the user did
/// (a drag, a key, a double click); the page decides the width. WinUI 3 has no splitter of its own.
/// </summary>
/// <remarks>
/// It derives from <see cref="ContentControl"/>, not from a panel, because only a control can take the keyboard focus.
/// The look is a <c>ControlTemplate</c> in the page's XAML: a transparent bar (so the whole width takes the pointer)
/// with a line in the middle. The control only switches the template's visual states: <c>Normal</c>, <c>PointerOver</c>
/// (hover) and <c>Pressed</c> (dragging), so the brushes stay theme resources in XAML. <c>ProtectedCursor</c> is a
/// protected member of <c>UIElement</c>, which is why the cursor is set from inside a subclass.
/// </remarks>
public sealed partial class ColumnSplitter : ContentControl
{
    // One arrow key press moves the edge this far, in DIP.
    private const double KeyStep = 16;

    // The names of the template's visual states (the group is CommonStates).
    private const string NormalState = "Normal";
    private const string PointerOverState = "PointerOver";
    private const string PressedState = "Pressed";

    private readonly DoubleClickDetector _doubleClick = new();
    private bool _dragging;
    private double _pressX;

    public ColumnSplitter()
    {
        IsTabStop = true;
        UseSystemFocusVisuals = true;

        // The bar can always be dragged, also when the column is closed: that is how it is opened again.
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
    }

    /// <summary>The user pressed the bar to start a drag.</summary>
    public event EventHandler? DragStarted;

    /// <summary>The pointer moved while dragging; the value is the distance from the press, in DIP (right is positive).</summary>
    public event EventHandler<double>? Dragged;

    /// <summary>The drag ended (button released, or the pointer was taken away).</summary>
    public event EventHandler? DragCompleted;

    /// <summary>
    /// A key asks for a step: plus or minus 16 DIP for the arrows, negative or positive infinity for Home and End.
    /// </summary>
    public event EventHandler<double>? Nudged;

    /// <summary>A double click, or Enter or Space: open or close the column.</summary>
    public event EventHandler? Toggled;

    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        base.OnPointerPressed(e);

        var point = e.GetCurrentPoint(null);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        Focus(FocusState.Pointer);
        e.Handled = true;

        // The double click is worked out from the presses, as on the gallery's tiles.
        if (_doubleClick.Press(0, (long)(point.Timestamp / 1000), SystemDoubleClick.IntervalMs))
        {
            Toggled?.Invoke(this, EventArgs.Empty);
            return;
        }

        // The press position is in window coordinates, which do not move when the column changes width.
        if (CapturePointer(e.Pointer))
        {
            _dragging = true;
            _pressX = point.Position.X;
            VisualStateManager.GoToState(this, PressedState, true);
            DragStarted?.Invoke(this, EventArgs.Empty);
        }
    }

    // Hover shows the accent line. While dragging, the line stays accent whatever the pointer does (it may leave the
    // thin bar when the column hits a limit), so the hover states are left alone until the drag ends.
    protected override void OnPointerEntered(PointerRoutedEventArgs e)
    {
        base.OnPointerEntered(e);

        if (!_dragging)
        {
            VisualStateManager.GoToState(this, PointerOverState, true);
        }
    }

    protected override void OnPointerExited(PointerRoutedEventArgs e)
    {
        base.OnPointerExited(e);

        if (!_dragging)
        {
            VisualStateManager.GoToState(this, NormalState, true);
        }
    }

    protected override void OnPointerMoved(PointerRoutedEventArgs e)
    {
        base.OnPointerMoved(e);

        if (_dragging)
        {
            Dragged?.Invoke(this, e.GetCurrentPoint(null).Position.X - _pressX);
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (_dragging)
        {
            ReleasePointerCapture(e.Pointer);
            EndDrag(e);
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        EndDrag(e);
    }

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        base.OnKeyDown(e);

        switch (e.Key)
        {
            case VirtualKey.Left:
                Nudged?.Invoke(this, -KeyStep);
                break;
            case VirtualKey.Right:
                Nudged?.Invoke(this, KeyStep);
                break;
            case VirtualKey.Home:
                Nudged?.Invoke(this, double.NegativeInfinity);
                break;
            case VirtualKey.End:
                Nudged?.Invoke(this, double.PositiveInfinity);
                break;
            case VirtualKey.Enter:
            case VirtualKey.Space:
                Toggled?.Invoke(this, EventArgs.Empty);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    // After a drag the line goes back to rest, or stays accent when the pointer was let go over the bar (the hover state
    // was not tracked while dragging, so the position decides).
    private void EndDrag(PointerRoutedEventArgs e)
    {
        if (_dragging)
        {
            _dragging = false;

            var position = e.GetCurrentPoint(this).Position;
            var isOver = position.X >= 0 && position.X <= ActualWidth && position.Y >= 0 && position.Y <= ActualHeight;
            VisualStateManager.GoToState(this, isOver ? PointerOverState : NormalState, true);

            DragCompleted?.Invoke(this, EventArgs.Empty);
        }
    }
}
