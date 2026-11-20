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

    private readonly ApplicationDataContainer _values = ApplicationData.Current.LocalSettings;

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
