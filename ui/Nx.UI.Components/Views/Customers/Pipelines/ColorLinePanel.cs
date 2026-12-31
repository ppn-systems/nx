// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;

namespace Nx.UI.Components.Views.Customers.Pipelines;

/// <summary>
/// The colours of a step, in one line when all fit. Where they do not, they stand in two equal lines, so that none is
/// left alone on the second.
/// </summary>
public sealed class ColorLinePanel : Panel
{
    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        Size cell = default;
        foreach (Control child in this.Children)
        {
            child.Measure(Size.Infinity);
            cell = new Size(Math.Max(cell.Width, child.DesiredSize.Width), Math.Max(cell.Height, child.DesiredSize.Height));
        }

        int columns = this.Columns(availableSize.Width, cell.Width);
        int rows = columns == 0 ? 0 : (this.Children.Count + columns - 1) / columns;
        return new Size(columns * cell.Width, rows * cell.Height);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        Size cell = default;
        foreach (Control child in this.Children)
        {
            cell = new Size(Math.Max(cell.Width, child.DesiredSize.Width), Math.Max(cell.Height, child.DesiredSize.Height));
        }

        int columns = this.Columns(finalSize.Width, cell.Width);
        for (int i = 0; i < this.Children.Count && columns > 0; i++)
        {
            this.Children[i].Arrange(new Rect(i % columns * cell.Width, i / columns * cell.Height, cell.Width, cell.Height));
        }

        return finalSize;
    }

    private int Columns(double width, double cell)
    {
        int count = this.Children.Count;
        if (count == 0 || cell <= 0)
        {
            return 0;
        }

        int columns = count;
        while (columns > 1 && columns * cell > width)
        {
            columns = (columns + 1) / 2;
        }

        return columns;
    }
}
