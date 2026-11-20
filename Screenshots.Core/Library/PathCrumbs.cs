namespace Screenshots.Core.Library;

/// <summary>One part of a folder path as a breadcrumb shows it.</summary>
/// <param name="Name">The part's text: a folder name, or the drive or share root for the first part.</param>
/// <param name="Path">The full path up to and including this part.</param>
/// <param name="IsSelectable">True for the album's own folder and the folders below it; false for the parts above the album.</param>
public sealed record PathCrumb(string Name, string Path, bool IsSelectable);

/// <summary>Splits the path of a folder in an album into breadcrumb parts.</summary>
public static class PathCrumbs
{
    /// <summary>
    /// The parts of <paramref name="nodePath"/> from its drive (or share) root down. The parts at or below
    /// <paramref name="albumRoot"/> are selectable; the parts above it are not. A trailing separator and letter case do not
    /// matter (as in the overlap check). A node that is not inside the album has no selectable part.
    /// </summary>
    public static IReadOnlyList<PathCrumb> Build(string albumRoot, string nodePath)
    {
        var root = Path.TrimEndingDirectorySeparator(albumRoot);
        var node = Path.TrimEndingDirectorySeparator(nodePath);

        var inside = string.Equals(root, node, StringComparison.OrdinalIgnoreCase)
            || node.StartsWith(FolderPaths.PrefixOf(root), StringComparison.OrdinalIgnoreCase);

        // Every part of the node's path from the top; the album's own folder is the part at this index.
        var parts = Split(node);
        var firstSelectable = inside ? Split(root).Count - 1 : int.MaxValue;

        var crumbs = new List<PathCrumb>(parts.Count);
        for (var i = 0; i < parts.Count; i++)
        {
            crumbs.Add(new PathCrumb(parts[i].Name, parts[i].Path, i >= firstSelectable));
        }

        return crumbs;
    }

    private static List<(string Name, string Path)> Split(string path)
    {
        var parts = new List<(string, string)>();
        var top = Path.GetPathRoot(path) ?? string.Empty;
        var current = top;
        if (top.Length > 0)
        {
            parts.Add((top, top));
        }

        var separators = new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar };
        foreach (var name in path[top.Length..].Split(separators, StringSplitOptions.RemoveEmptyEntries))
        {
            current = current.Length == 0 ? name : Path.Join(current, name);
            parts.Add((name, current));
        }

        return parts;
    }
}
