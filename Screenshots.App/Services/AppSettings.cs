using System;
using Windows.Storage;

namespace Screenshots.App.Services;

/// <summary>
/// The user's choices that are not library data. They live in the package's local settings, not in
/// the database, and are only available to a packaged app.
/// </summary>
public sealed class AppSettings
{
    private const string IndexingPausedKey = "IndexingPaused";

    private const string InfoPanelOpenKey = "InfoPanelOpen";

    private const string AlbumsColumnWidthKey = "AlbumsColumnWidth";

    private const string AlbumsColumnCollapsedKey = "AlbumsColumnCollapsed";

    /// <summary>The narrowest the Albums page's list column can be dragged, in DIP.</summary>
    public const double AlbumsColumnMinWidth = 200;

    /// <summary>The widest it can be, in DIP. The page also keeps it under 40% of its own width.</summary>
    public const double AlbumsColumnMaxWidth = 480;

    public const double AlbumsColumnDefaultWidth = 260;

    private readonly ApplicationDataContainer _values = ApplicationData.Current.LocalSettings;

    /// <summary>
    /// The width the Albums page's list column opens to, in DIP: the last width it was open at, so it is never 0 (a
    /// closed column keeps it). A stored value that is missing, not a number or outside the allowed range reads as the
    /// default or the nearest limit.
    /// </summary>
    public double AlbumsColumnWidth
    {
        get
        {
            var stored = _values.Values[AlbumsColumnWidthKey] is double width && double.IsFinite(width)
                ? width
                : AlbumsColumnDefaultWidth;
            return Math.Clamp(stored, AlbumsColumnMinWidth, AlbumsColumnMaxWidth);
        }

        set => _values.Values[AlbumsColumnWidthKey] = value;
    }

    /// <summary>True when the user closed the Albums page's list column; it stays closed after a restart.</summary>
    public bool AlbumsColumnCollapsed
    {
        get => _values.Values[AlbumsColumnCollapsedKey] is true;
        set => _values.Values[AlbumsColumnCollapsedKey] = value;
    }

    /// <summary>True when the gallery's info panel is open. It is open until the user closes it.</summary>
    public bool InfoPanelOpen
    {
        get => _values.Values[InfoPanelOpenKey] is not false;
        set => _values.Values[InfoPanelOpenKey] = value;
    }

    /// <summary>True when the user paused the background work; it stays paused after a restart.</summary>
    public bool IndexingPaused
    {
        get => _values.Values[IndexingPausedKey] is true;
        set => _values.Values[IndexingPausedKey] = value;
    }
}
