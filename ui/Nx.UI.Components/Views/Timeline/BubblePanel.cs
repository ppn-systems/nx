// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;
using Nx.UI.Components.Controls;

namespace Nx.UI.Components.Views.Timeline;

/// <summary>
/// Stacks the parts of a message bubble. The last child is the line with the time: right after text it stands at the end
/// of the last line of that text when there is room, and has a line of its own otherwise.
/// </summary>
public sealed class BubblePanel : Panel
{
    private const double Spacing = 5;

    /// <summary>The least room between the last word and the time.</summary>
    private const double MetaGap = 12;

    /// <summary>Set on the line with the time: it lies on the picture before it and takes no height of its own.</summary>
    public static readonly AttachedProperty<bool> OnPictureProperty =
        AvaloniaProperty.RegisterAttached<BubblePanel, Control, bool>("OnPicture");

    /// <summary>The distance of a line on a picture from the picture's right and lower edges.</summary>
    private const double PictureInset = 6;

    private bool _metaBesideText;

    // Another text can end elsewhere and still measure the same, and then nothing would ask this panel to measure again.
    static BubblePanel() => AffectsParentMeasure<BubblePanel>(RichMessageTextControl.SpansProperty, OnPictureProperty);

    /// <summary>Gets <see cref="OnPictureProperty"/>.</summary>
    public static bool GetOnPicture(Control element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(OnPictureProperty);
    }

    /// <summary>Sets <see cref="OnPictureProperty"/>.</summary>
    public static void SetOnPicture(Control element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        _ = element.SetValue(OnPictureProperty, value);
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0;
        double height = 0;
        Control? last = null;
        _metaBesideText = false;
        for (int i = 0; i < this.Children.Count; i++)
        {
            Control child = this.Children[i];
            child.Measure(availableSize.WithHeight(double.PositiveInfinity));
            if (!child.IsVisible)
            {
                continue;
            }

            if (i == this.Children.Count - 1 && last is RichMessageTextControl text)
            {
                double line = text.LastLineWidth + MetaGap + child.DesiredSize.Width;
                if (line <= availableSize.Width)
                {
                    _metaBesideText = true;
                    return new Size(Math.Max(width, line), height);
                }
            }

            if (i == this.Children.Count - 1 && last is not null && GetOnPicture(child))
            {
                break;
            }

            width = Math.Max(width, child.DesiredSize.Width);
            height += child.DesiredSize.Height + (last is null ? 0 : Spacing);
            last = child;
        }

        return new Size(width, height);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        double top = 0;
        bool first = true;
        double lastWidth = 0;
        for (int i = 0; i < this.Children.Count; i++)
        {
            Control child = this.Children[i];
            if (!child.IsVisible)
            {
                continue;
            }

            Size desired = child.DesiredSize;
            if (_metaBesideText && i == this.Children.Count - 1)
            {
                child.Arrange(new Rect(finalSize.Width - desired.Width, top - desired.Height, desired.Width, desired.Height));
                continue;
            }

            if (!first && i == this.Children.Count - 1 && GetOnPicture(child))
            {
                child.Arrange(new Rect(
                    Math.Max(0, lastWidth - desired.Width - PictureInset), top - desired.Height - PictureInset, desired.Width, desired.Height));
                continue;
            }

            top += first ? 0 : Spacing;
            lastWidth = desired.Width;
            child.Arrange(new Rect(0, top, finalSize.Width, desired.Height));
            top += desired.Height;
            first = false;
        }

        return finalSize;
    }
}
