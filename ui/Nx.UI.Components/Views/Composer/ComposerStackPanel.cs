// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;

namespace Nx.UI.Components.Views.Composer;

/// <summary>
/// The composer's three parts from top to bottom: what stands above the text box, the box, and what stands below it.
/// With room to spare it is a stack. Short of room the box keeps its height and the two others share what is left, the
/// part below first; each of them scrolls.
/// </summary>
public sealed class ComposerStackPanel : Panel
{
    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        if (this.Children.Count != 3)
        {
            return base.MeasureOverride(availableSize);
        }

        double left = availableSize.Height;
        double width = 0;
        double height = 0;

        // The box, then below, then above.
        for (int index = 1; index >= 0; index = index == 1 ? 2 : index == 2 ? 0 : -1)
        {
            Control child = this.Children[index];
            child.Measure(new Size(availableSize.Width, index == 1 ? double.PositiveInfinity : left));
            left = Math.Max(0, left - child.DesiredSize.Height);
            height += child.DesiredSize.Height;
            width = Math.Max(width, child.DesiredSize.Width);
        }

        return new Size(width, height);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        double top = 0;
        foreach (Control child in this.Children)
        {
            child.Arrange(new Rect(0, top, finalSize.Width, child.DesiredSize.Height));
            top += child.DesiredSize.Height;
        }

        return new Size(finalSize.Width, top);
    }
}
