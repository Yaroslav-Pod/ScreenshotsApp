namespace Screenshots.Core.Abstractions;

/// <summary>
/// Where Core keeps its files. The app supplies its packaged data folder and tests supply a
/// temporary one, so Core never decides locations itself.
/// </summary>
public interface IAppPaths
{
    /// <summary>Folder that holds everything the app writes. It may not exist yet.</summary>
    string DataFolder { get; }

    /// <summary>Full path of the SQLite database file, inside <see cref="DataFolder"/>.</summary>
    string DatabasePath { get; }

    /// <summary>Folder that holds the thumbnail files, inside <see cref="DataFolder"/>. It may not exist yet.</summary>
    string ThumbnailsFolder { get; }

    /// <summary>Folder that holds the downloaded model files, inside <see cref="DataFolder"/>. It may not exist yet.</summary>
    string ModelsFolder { get; }
}
