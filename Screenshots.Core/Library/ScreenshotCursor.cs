namespace Screenshots.Core.Library;

/// <summary>
/// A place in a list of screenshot ids, for walking to the previous and next one. The list is copied when the cursor is
/// made, so it is a snapshot; ids that left the library afterwards are told to <see cref="Remove"/> and are skipped
/// from then on. A removed current id keeps its place in the list, so the walk goes on from where it was.
/// </summary>
public sealed class ScreenshotCursor
{
    private readonly long[] _ids;
    private readonly HashSet<long> _inList;
    private readonly HashSet<long> _gone = [];

    // How many ids of the snapshot are in _gone (the opened id is in _gone without being in the snapshot).
    private int _removedFromList;

    // Index of the current id in _ids; -1 when the opened id is not in the list, which counts as a place before the first.
    private int _index;

    public ScreenshotCursor(IReadOnlyList<long> ids, long openedId)
    {
        _ids = [.. ids];
        _inList = [.. _ids];
        _index = Array.IndexOf(_ids, openedId);
        Current = openedId;
        if (_index < 0)
        {
            _gone.Add(openedId);
        }
    }

    /// <summary>The id the cursor is on. It stays the same after a <see cref="Remove"/> of itself (see <see cref="IsCurrentGone"/>).</summary>
    public long Current { get; private set; }

    /// <summary>True when the current id is not in the library any more, or was never in the list.</summary>
    public bool IsCurrentGone => _gone.Contains(Current);

    /// <summary>How many ids of the snapshot are still there.</summary>
    public int Count => _inList.Count - _removedFromList;

    /// <summary>The 1-based place of the current id among the ids still there, or 0 when the current id is gone.</summary>
    public int Position
    {
        get
        {
            if (IsCurrentGone)
            {
                return 0;
            }

            var position = 1;
            for (var i = 0; i < _index; i++)
            {
                if (!_gone.Contains(_ids[i]))
                {
                    position++;
                }
            }

            return position;
        }
    }

    public bool HasPrevious => FindBefore() >= 0;

    public bool HasNext => FindAfter() >= 0;

    /// <summary>Moves to the nearest earlier id that is still there. False (and no move) when there is none.</summary>
    public bool Previous() => MoveToIndex(FindBefore());

    /// <summary>Moves to the nearest later id that is still there. False (and no move) when there is none.</summary>
    public bool Next() => MoveToIndex(FindAfter());

    /// <summary>Moves straight to this id. False (and no move) when it is not in the snapshot or has been removed.</summary>
    public bool MoveTo(long id) => !_gone.Contains(id) && MoveToIndex(Array.IndexOf(_ids, id));

    /// <summary>Marks these ids as no longer in the library. An id that is not in the snapshot is ignored.</summary>
    public void Remove(IEnumerable<long> goneIds)
    {
        foreach (var id in goneIds)
        {
            if (_inList.Contains(id) && _gone.Add(id))
            {
                _removedFromList++;
            }
        }
    }

    private int FindBefore()
    {
        for (var i = _index - 1; i >= 0; i--)
        {
            if (!_gone.Contains(_ids[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private int FindAfter()
    {
        for (var i = _index + 1; i < _ids.Length; i++)
        {
            if (!_gone.Contains(_ids[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private bool MoveToIndex(int index)
    {
        if (index < 0)
        {
            return false;
        }

        _index = index;
        Current = _ids[index];
        return true;
    }
}
