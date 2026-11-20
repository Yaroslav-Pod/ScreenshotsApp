using System;
using System.Collections.Generic;
using System.Linq;

namespace Screenshots.App.ViewModels;

/// <summary>
/// The album search: which part of the tree a typed text leaves. Pure; it works on the tree already in memory and
/// never changes the nodes it is given.
/// </summary>
internal static class AlbumTreeFilter
{
    /// <summary>
    /// A node matches when its name contains the text (current culture, ignoring case), at any depth. The result holds
    /// every match with its ancestors, and drops the rest. A match keeps its own subtree and its own expanded state. An
    /// ancestor that only leads to a match is a copy, expanded so the match is visible; the original nodes keep the
    /// expanded state the user chose, so clearing the text brings the tree back as it was. Empty text returns the
    /// roots unchanged.
    /// </summary>
    public static IReadOnlyList<AlbumNode> Apply(IReadOnlyList<AlbumNode> roots, string text)
    {
        var filter = text.Trim();
        return filter.Length == 0
            ? roots
            : [.. roots.Select(root => Keep(root, filter)).OfType<AlbumNode>()];
    }

    private static AlbumNode? Keep(AlbumNode node, string filter)
    {
        if (node.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase))
        {
            return node;
        }

        var kept = node.Children.Select(child => Keep(child, filter)).OfType<AlbumNode>().ToList();
        return kept.Count == 0
            ? null
            : new AlbumNode(node.FolderId, node.Name, node.Path, node.ScreenshotCount, node.IsAlbum, kept) { IsExpanded = true };
    }
}
