using System.Collections.Generic;
using System.Linq;
using Screenshots.Core.Abstractions;
using Screenshots.Core.Search;

namespace Screenshots.App.ViewModels;

/// <summary>
/// The recognized text as a panel shows it, with the places of the found words to mark. The text and the places travel
/// together because the places are offsets in that exact text: a panel that got a new text and the old places (or the other
/// way round) would mark the wrong letters.
/// </summary>
/// <param name="Text">The lines joined with one line break.</param>
/// <param name="Ranges">The found words as places in <paramref name="Text"/>; empty outside a search.</param>
public sealed record DisplayedText(string Text, IReadOnlyList<CharRange> Ranges)
{
    public static DisplayedText Empty { get; } = new(string.Empty, []);

    /// <summary>The found text of a search when there is one, else the plain lines with nothing marked.</summary>
    public static DisplayedText From(IReadOnlyList<OcrLine> lines, FoundText? found) =>
        found is null
            ? new DisplayedText(string.Join('\n', lines.Select(line => line.Text)), [])
            : new DisplayedText(found.Text, found.Ranges);
}
