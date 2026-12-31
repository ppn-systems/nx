// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Nx.Web.ViewModels.Abstractions;

/// <summary>
/// The script of the file library: it tells which cards are on screen, keeps the small copies, draws the picture of the
/// dialog and saves a file. The bytes never pass through .NET.
/// </summary>
public interface ILibraryScript
{
    /// <summary>
    /// Watches the cards inside the element with the id <paramref name="containerId"/>, those added and removed later
    /// included. <paramref name="seen"/> hears what came into view and what left it, <paramref name="more"/> that the end
    /// of the cards is in view.
    /// </summary>
    Task WatchAsync(string containerId, Action<IReadOnlyList<LibrarySighting>> seen, Action more);

    /// <summary>Stops watching.</summary>
    Task UnwatchAsync();

    /// <summary>Draws the kept copy of a file into its card. False when there is no copy.</summary>
    Task<bool> PaintAsync(int key, Guid file);

    /// <summary>Fetches a picture, keeps a small copy and draws it into the card. Also says how many bytes were read.</summary>
    Task<(LibraryPicture Result, long Bytes)> LoadAsync(int key, Guid file, string url);

    /// <summary>Draws a picture into the canvas with the id <paramref name="elementId"/>, if it still belongs to <paramref name="file"/>.</summary>
    Task<LibraryPicture> OpenAsync(string elementId, Guid file, string url);

    /// <summary>Stops the picture of the dialog and empties its canvas.</summary>
    Task CloseAsync();

    /// <summary>Saves what is behind <paramref name="url"/> to the user's device under a safe name.</summary>
    Task<TransferResult> SaveAsync(string url, string name, string contentType, string fallbackName);

    /// <summary>Drops every copy, canvas and saved byte and stops the library's transfers, and no other.</summary>
    Task ClearAsync();
}

/// <summary>A card that came into view or left it.</summary>
/// <param name="Key">What the script knows the card by.</param>
/// <param name="File">The stored file.</param>
/// <param name="Shown">Whether it is on screen.</param>
public readonly record struct LibrarySighting(int Key, Guid File, bool Shown);

/// <summary>How fetching a picture of the library ended.</summary>
public enum LibraryPicture
{
    /// <summary>It is drawn.</summary>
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
