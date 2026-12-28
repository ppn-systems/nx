// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;

namespace Nx.Shell.Platform;

/// <summary>
/// Where a phone head that measures the on-screen keyboard itself says what it covers. A head that does not, such as
/// iOS, is followed through the input pane of the window.
/// </summary>
public static class KeyboardHost
{
    /// <summary>Gets or sets whether a head reports here; set before the shell starts.</summary>
    public static bool IsReportedByHead { get; set; }

    /// <summary>The covered area in the coordinates of the window's content; empty when there is none.</summary>
    public static Rect Area { get; private set; }

    /// <summary>Raised on the UI thread when <see cref="Area"/> changed.</summary>
    public static event Action<Rect>? AreaChanged;

    /// <summary>Takes the area the keyboard covers now.</summary>
    public static void Report(Rect area)
    {
        if (area != Area)
        {
            Area = area;
            AreaChanged?.Invoke(area);
        }
    }
}
