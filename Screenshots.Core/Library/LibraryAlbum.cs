namespace Screenshots.Core.Library;

/// <summary>A watched folder with how many screenshots it holds and the folders below it.</summary>
/// <param name="ScreenshotCount">Every screenshot of the album, including those in subfolders.</param>
/// <param name="Subfolders">The first level of folders below the album that hold screenshots, by name.</param>
public sealed record LibraryAlbum(LibraryFolder Folder, int ScreenshotCount, IReadOnlyList<LibrarySubfolder> Subfolders);

/// <summary>A folder inside an album. It exists only while it holds screenshots; nothing is stored for it.</summary>
/// <param name="Name">The last part of the path.</param>
/// <param name="Path">The full directory path.</param>
/// <param name="ScreenshotCount">Screenshots in this folder and everything below it.</param>
/// <param name="Children">The folders directly below this one that hold screenshots, by name.</param>
public sealed record LibrarySubfolder(string Name, string Path, int ScreenshotCount, IReadOnlyList<LibrarySubfolder> Children);
