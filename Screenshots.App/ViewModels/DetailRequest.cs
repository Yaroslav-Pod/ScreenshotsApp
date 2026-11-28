using System;
using System.Collections.Generic;

namespace Screenshots.App.ViewModels;

/// <summary>
/// What a list page hands to the Detail page when it opens a screenshot: the list as it was on screen and where to start.
/// It is the navigation parameter, so Detail needs no knowledge of which page it was opened from.
/// </summary>
/// <param name="Items">
/// The tiles of the list in the order shown. A read of the list replaces its whole collection, so this one is a snapshot;
/// the tiles are the grid's own, which is how the filmstrip gets thumbnails the background work finishes later.
/// </param>
/// <param name="OpenedId">The screenshot to show first.</param>
/// <param name="Albums">The albums the Album row is named from.</param>
/// <param name="Viewed">
/// Called once when Detail is left, with the id of the screenshot last shown, so the list can select it again.
/// </param>
/// <param name="SearchText">
/// What the list was searched with, or null for a normal list. In a search, Detail marks the found words in each text.
/// </param>
public sealed record DetailRequest(
    IReadOnlyList<ScreenshotItem> Items,
    long OpenedId,
    IReadOnlyList<AlbumOption> Albums,
    Action<long> Viewed,
    string? SearchText = null);
