// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;

namespace Nx.UI.Components.Views.Customers.Pipelines;

/// <summary>
/// The stage of a row: its dot, the name of its pipeline, a separator and the name of the stage. In a row that is too
/// narrow the pipeline name is trimmed first, then left out with the separator, and only then is the stage name trimmed.
/// </summary>
public sealed class StageNamePanel : Panel
{
    // Less than this shows no more than an ellipsis.
    private const double LeastPipeline = 28;

    private double _pipeline;
    private double _separator;
    private double _step;

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        if (this.Children is not [var dot, var pipeline, var separator, var step])
        {
            return base.MeasureOverride(availableSize);
        }

        Size unbounded = new(double.PositiveInfinity, availableSize.Height);
        foreach (Control child in this.Children)
        {
            child.Measure(unbounded);
        }

        _pipeline = pipeline.DesiredSize.Width;
        _separator = separator.DesiredSize.Width;
        _step = step.DesiredSize.Width;
        double natural = dot.DesiredSize.Width + _pipeline + _separator + _step;
        if (natural > availableSize.Width)
        {
            double room = availableSize.Width - dot.DesiredSize.Width - _separator - _step;
            if (room >= Math.Min(_pipeline, LeastPipeline))
            {
                _pipeline = Math.Min(_pipeline, room);
            }
            else
            {
                _pipeline = _separator = 0;
                _step = Math.Max(0, availableSize.Width - dot.DesiredSize.Width);
            }

            pipeline.Measure(new Size(_pipeline, availableSize.Height));
            separator.Measure(new Size(_separator, availableSize.Height));
            step.Measure(new Size(_step, availableSize.Height));
        }

        double height = 0;
        foreach (Control child in this.Children)
        {
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(Math.Min(natural, availableSize.Width), height);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (this.Children is not [var dot, var pipeline, var separator, var step])
        {
            return base.ArrangeOverride(finalSize);
        }

        double x = 0;
        Place(dot, dot.DesiredSize.Width);
        Place(pipeline, _pipeline);
        Place(separator, _separator);
        Place(step, _step);
        return finalSize;

        void Place(Control child, double width)
        {
            child.Arrange(new Rect(x, (finalSize.Height - child.DesiredSize.Height) / 2, width, child.DesiredSize.Height));
            x += width;
        }
    }
}
