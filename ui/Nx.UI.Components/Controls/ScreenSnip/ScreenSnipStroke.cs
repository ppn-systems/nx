// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Avalonia;

namespace Nx.UI.Components.Controls.ScreenSnip;

/// <summary>
/// Vector markup stroke drawn over a snipping selection region.
/// </summary>
public sealed class ScreenSnipStroke
{
    /// <summary>Initializes a rectangle annotation stroke.</summary>
    public ScreenSnipStroke(Rect bounds)
    {
        this.Kind = ScreenSnipAnnotationKind.Rectangle;
        this.Bounds = bounds;
        this.Points = [];
    }

    /// <summary>Initializes a freehand pen annotation stroke.</summary>
    public ScreenSnipStroke(IReadOnlyList<Point> points)
    {
        this.Kind = ScreenSnipAnnotationKind.Pen;
        this.Bounds = default;
        this.Points = points;
    }

    /// <summary>Annotation kind.</summary>
    public ScreenSnipAnnotationKind Kind { get; }

    /// <summary>Logical bounds for rectangle annotations.</summary>
    public Rect Bounds { get; }

    /// <summary>Logical polyline points for pen annotations.</summary>
    public IReadOnlyList<Point> Points { get; }
}
