// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Components.Controls.ScreenSnip;

/// <summary>
/// Drawing tool mode inside the interactive region screen snipping overlay.
/// </summary>
public enum ScreenSnipAnnotationKind
{
    /// <summary>Standard selection/move/resize mode.</summary>
    None = 0,

    /// <summary>Red outline rectangle annotation.</summary>
    Rectangle = 1,

    /// <summary>Red freehand pen stroke annotation.</summary>
    Pen = 2,
}
