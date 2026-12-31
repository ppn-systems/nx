// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace.Rooms.Details;

/// <summary>Widths of the right-hand conversation details drawer on non-compact layouts.</summary>
public static class DetailsPaneWidths
{
    /// <summary>Width of the details drawer on wide hosts, the same for every sub-pane.</summary>
    public const double Panel = 400;

    /// <summary>Width used on mid-size hosts so the timeline stays usable.</summary>
    public const double LegacyMinimum = 292;

    /// <summary>Host width at or above which the drawer may grow beyond <see cref="LegacyMinimum"/>.</summary>
    public const double WideHostThreshold = 1100;

    /// <summary>Resolves the drawer width for a host width on a non-compact layout.</summary>
    public static double Resolve(double hostWidth)
        => hostWidth < WideHostThreshold ? LegacyMinimum : Panel;
}
