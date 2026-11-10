using System.IO;
using Screenshots.Core.Abstractions;
using Windows.Storage;

namespace Screenshots.App.Services;

/// <summary>
/// Data locations for the packaged app. Uses the package's local cache folder, which stays on
/// this machine; the local folder is eligible for cloud backup.
/// </summary>
internal sealed class PackagedAppPaths : IAppPaths
{
    public string DataFolder { get; } = ApplicationData.Current.LocalCacheFolder.Path;

    public string DatabasePath => Path.Combine(DataFolder, "screenshots.db");

    public string ThumbnailsFolder => Path.Combine(DataFolder, "thumbs");

    public string ModelsFolder => Path.Combine(DataFolder, "models");
}
