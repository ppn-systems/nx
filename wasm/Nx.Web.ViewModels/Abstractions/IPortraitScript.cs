// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Nx.Web.ViewModels.Abstractions;

/// <summary>
/// The script that draws the pictures members set of themselves into the circles of the page. It tells which circles are
/// on screen and keeps the small copies it made; the picture's bytes never pass through .NET.
/// </summary>
public interface IPortraitScript
{
    /// <summary>
    /// Watches the circles inside the element with the id <paramref name="containerId"/>, those added and removed later
    /// included, and hands what it sees to <paramref name="seen"/>.
    /// </summary>
    Task WatchAsync(string containerId, Action<IReadOnlyList<PortraitSighting>> seen);

    /// <summary>Stops watching.</summary>
    Task UnwatchAsync(string containerId);

    /// <summary>
    /// Draws the kept copy of <paramref name="picture"/> into the circle <paramref name="key"/>, if it is still on screen
    /// for that member and picture. False when there is no copy; the circle then shows no picture.
    /// </summary>
    Task<bool> PaintAsync(int key, Guid member, Guid picture);

    /// <summary>
    /// Fetches the picture behind <paramref name="url"/>, keeps a small copy under <paramref name="picture"/> and draws it
    /// into the circle. Also says how many bytes were read.
    /// </summary>
    Task<(PortraitLoadResult Result, long Bytes)> LoadAsync(int key, Guid member, Guid picture, string url);

    /// <summary>Takes the picture off a circle.</summary>
    Task HideAsync(int key);

    /// <summary>Drops every copy, takes every picture off and stops what runs.</summary>
    Task ClearAsync();
}

/// <summary>A circle that came into view or left it.</summary>
/// <param name="Key">What the script knows the circle by.</param>
/// <param name="Member">Whose circle it is.</param>
/// <param name="Picture">The picture the row brought, empty for none; null when the row does not know.</param>
/// <param name="Head">Whether it is the head of a page, which also loads after the budget is used up.</param>
/// <param name="Shown">Whether it is on screen.</param>
public readonly record struct PortraitSighting(int Key, Guid Member, Guid? Picture, bool Head, bool Shown);

/// <summary>How fetching a picture ended.</summary>
public enum PortraitLoadResult
{
    /// <summary>A copy is kept.</summary>
    Drawn,

    /// <summary>Too large, of a kind that is not shown, or broken.</summary>
    Unreadable,

    /// <summary>The link is not of the configured origin; nothing was sent.</summary>
    ForeignOrigin,

    /// <summary>The store gave no usable answer.</summary>
    Failed,

    /// <summary>It was stopped from the portal.</summary>
    Stopped,
}
