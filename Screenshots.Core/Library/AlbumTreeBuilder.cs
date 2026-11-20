namespace Screenshots.Core.Library;

/// <summary>
/// Derives an album's folder tree and its counts from the paths of its screenshots. Pure: subfolders have no table,
/// so the tree is rebuilt from <c>images.path</c> whenever it is asked for.
/// </summary>
internal static class AlbumTreeBuilder
{
    private static readonly char[] Separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];

    /// <summary>
    /// The folders below <paramref name="albumPath"/> that hold screenshots, each counting everything below it.
    /// A path that is not inside the album is ignored. Names sort by the current culture, ignoring case.
    /// </summary>
    public static IReadOnlyList<LibrarySubfolder> Build(string albumPath, IEnumerable<string> screenshotPaths)
    {
        var prefix = FolderPaths.PrefixOf(albumPath);
        var root = new Node(albumPath);

        foreach (var path in screenshotPaths)
        {
            if (!path.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            // Every part but the last is a folder; the last is the file name.
            var parts = path[prefix.Length..].Split(Separators, StringSplitOptions.RemoveEmptyEntries);
            var node = root;
            for (var i = 0; i < parts.Length - 1; i++)
            {
                node = node.Child(parts[i]);
                node.Count++;
            }
        }

        return root.ToSubfolders();
    }

    private sealed class Node(string fullPath)
    {
        private readonly Dictionary<string, Node> _children = new(StringComparer.Ordinal);

        public string FullPath { get; } = fullPath;

        public int Count { get; set; }

        public Node Child(string name)
        {
            if (!_children.TryGetValue(name, out var child))
            {
                child = new Node(Path.Combine(FullPath, name));
                _children.Add(name, child);
            }

            return child;
        }

        public IReadOnlyList<LibrarySubfolder> ToSubfolders() =>
        [
            .. _children
                .OrderBy(pair => pair.Key, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new LibrarySubfolder(pair.Key, pair.Value.FullPath, pair.Value.Count, pair.Value.ToSubfolders())),
        ];
    }
}
