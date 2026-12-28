// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;

namespace Nx.UI.Components.Behaviors;

/// <summary>How far the content has to end above its place so that an on-screen keyboard does not cover it.</summary>
public static class KeyboardLift
{
    // Pixels turned into device independent units do not add up exactly.
    private const double Rounding = 1;

    /// <summary>
    /// The part of the content that lies below the keyboard's top edge. All values are in the same coordinates:
    /// <paramref name="contentBottom"/> is where the content ends without a keyboard, <paramref name="windowBottom"/>
    /// where the window ends, and <paramref name="keyboard"/> what the platform says the keyboard takes. A window the
    /// system already made shorter gives 0, and so does a keyboard that floats: it does not reach the window's bottom.
    /// </summary>
    public static double Of(double contentBottom, double windowBottom, Rect keyboard)
        => keyboard.Height <= 0 || keyboard.Width <= 0 || keyboard.Bottom < windowBottom - Rounding
            ? 0
            : Math.Clamp(contentBottom - keyboard.Top, 0, Math.Max(0, contentBottom));
}
