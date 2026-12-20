// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.ViewModels.Workspace;

/// <summary>Widths of the right-hand conversation details drawer on non-compact layouts.</summary>
public static class DetailsPaneWidths
{
    /// <summary>Width of the overview and the non-media sub-panes on a wide host.</summary>
    public const double Overview = 340;

    /// <summary>Width of the media storage panes (photos/videos, files, links) on a wide host.</summary>
    public const double MediaStorage = 400;

    /// <summary>Width used on mid-size hosts so the timeline stays usable.</summary>
    public const double LegacyMinimum = 292;

    /// <summary>Host width at or above which the drawer may grow beyond <see cref="LegacyMinimum"/>.</summary>
    public const double WideHostThreshold = 1100;

    /// <summary>Resolves the drawer width for the active sub-pane on a non-compact layout.</summary>
    public static double Resolve(DetailsSubPane subPane, double hostWidth)
    {
        if (hostWidth < WideHostThreshold)
        {
            return LegacyMinimum;
        }

        return subPane is DetailsSubPane.PhotosVideos or DetailsSubPane.Files or DetailsSubPane.Links
            ? MediaStorage
            : Overview;
    }
}
