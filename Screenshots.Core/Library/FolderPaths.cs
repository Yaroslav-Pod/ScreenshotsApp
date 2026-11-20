namespace Screenshots.Core.Library;

/// <summary>Path text rules shared by the subfolder tree and the subfolder filter.</summary>
internal static class FolderPaths
{
    /// <summary>
    /// The text every file path inside <paramref name="directory"/> starts with: the directory and one separator
    /// (a drive root such as <c>C:\</c> already ends in one). Ending in the separator keeps <c>Games2</c> from
    /// matching <c>Games</c>.
    /// </summary>
    public static string PrefixOf(string directory) =>
        Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar;
}
