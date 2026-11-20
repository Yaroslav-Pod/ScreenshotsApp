namespace Screenshots.Core.Library;

/// <summary>
/// Tells a double click from two single ones when the control does not raise a double-tap event: it is fed every
/// press and remembers the last one. It has no clock and no system calls, so the caller passes the time and the
/// system's double-click time.
/// </summary>
/// <remarks>
/// The time and the item are checked, not the distance. The system's double-click rectangle (usually 4 x 4 physical
/// pixels) is meant for text and small targets; two presses on the same tile are a double click wherever inside it
/// they land, and a press on another tile starts a new pair.
/// </remarks>
public sealed class DoubleClickDetector
{
    private bool _hasPress;
    private long _itemId;
    private long _timeMs;

    /// <summary>
    /// Records a press and returns true when it completes a double click: the previous press was on the same item
    /// and not longer ago than the interval. A double click forgets the stored press, so a third press starts a new
    /// pair. Any other press becomes the stored one.
    /// </summary>
    /// <param name="itemId">The item that was pressed.</param>
    /// <param name="timeMs">When it was pressed, in milliseconds on any clock that only moves forward.</param>
    /// <param name="intervalMs">The system's double-click time: the longest time between the two presses.</param>
    public bool Press(long itemId, long timeMs, int intervalMs)
    {
        if (_hasPress && _itemId == itemId && timeMs >= _timeMs && timeMs - _timeMs <= intervalMs)
        {
            _hasPress = false;
            return true;
        }

        _hasPress = true;
        _itemId = itemId;
        _timeMs = timeMs;
        return false;
    }

    /// <summary>Forgets the stored press, for example when a press lands on nothing.</summary>
    public void Reset() => _hasPress = false;
}
