// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;

namespace Nx.UI.Components.Controls;

/// <summary>
/// Columns side by side that share a width equally, none narrower or wider than its bounds. Many columns are wider than
/// the width together, and the scroll viewer around them scrolls.
/// </summary>
public sealed class SharedColumnsPanel : Panel
{
    private const double Narrowest = 264;
    private const double Widest = 440;
    private const double Gap = 6;

    /// <summary>The width to share. A scroll viewer measures with no bound, so it is given here.</summary>
    public static readonly StyledProperty<double> SharedWidthProperty =
        AvaloniaProperty.Register<SharedColumnsPanel, double>(nameof(SharedWidth));

    static SharedColumnsPanel() => AffectsMeasure<SharedColumnsPanel>(SharedWidthProperty);

    /// <summary>The width to share. A scroll viewer measures with no bound, so it is given here.</summary>
    public double SharedWidth
    {
        get => this.GetValue(SharedWidthProperty);
        set => this.SetValue(SharedWidthProperty, value);
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        int count = this.Children.Count;
        double width = this.ColumnWidth();
        double height = 0;
        for (int i = 0; i < count; i++)
        {
            this.Children[i].Measure(new Size(width, availableSize.Height));
            height = Math.Max(height, this.Children[i].DesiredSize.Height);
        }

        return new Size(count == 0 ? 0 : (count * (width + Gap)) - Gap, height);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        double width = this.ColumnWidth();
        for (int i = 0; i < this.Children.Count; i++)
        {
            this.Children[i].Arrange(new Rect(i * (width + Gap), 0, width, finalSize.Height));
        }

        return finalSize;
    }

    private double ColumnWidth()
    {
        int count = Math.Max(1, this.Children.Count);
        double room = this.SharedWidth - this.Margin.Left - this.Margin.Right - ((count - 1) * Gap);
        return Math.Clamp(Math.Floor(room / count), Narrowest, Widest);
    }
}
