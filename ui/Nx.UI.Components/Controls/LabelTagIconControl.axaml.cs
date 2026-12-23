// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Nx.UI.Core.Text;

namespace Nx.UI.Components.Controls;

/// <summary>
/// Colored tag icon rendering a personal conversation label palette swatch (<c>0..7</c>).
/// </summary>
public sealed partial class LabelTagIconControl : UserControl
{
    /// <summary>Identifies the <see cref="ColorIndex"/> styled property (<c>0..7</c>).</summary>
    public static readonly StyledProperty<int> ColorIndexProperty =
        AvaloniaProperty.Register<LabelTagIconControl, int>(nameof(ColorIndex));

    /// <summary>Identifies the <see cref="TagSize"/> styled property.</summary>
    public static readonly StyledProperty<double> TagSizeProperty =
        AvaloniaProperty.Register<LabelTagIconControl, double>(nameof(TagSize), 15.0);

    /// <summary>Initializes a new <see cref="LabelTagIconControl"/>.</summary>
    public LabelTagIconControl()
    {
        this.InitializeComponent();
        this.UpdateTagBrush();
    }

    /// <summary>Label palette index (<c>0..7</c>).</summary>
    public int ColorIndex
    {
        get => this.GetValue(ColorIndexProperty);
        set => this.SetValue(ColorIndexProperty, value);
    }

    /// <summary>Icon width and height in device-independent pixels.</summary>
    public double TagSize
    {
        get => this.GetValue(TagSizeProperty);
        set => this.SetValue(TagSizeProperty, value);
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        this.UpdateTagBrush();
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);

        if (change.Property == ColorIndexProperty)
        {
            this.UpdateTagBrush();
        }
    }

    private void UpdateTagBrush()
    {
        int index = AvatarPalette.NormalizeIndex(this.ColorIndex, 8);
        string key = string.Create(CultureInfo.InvariantCulture, $"Nx.LabelColor{index}");
        // The theme holds the colours; before the control is in a tree there is none to find, and attaching asks again.
        if (this.TryFindResource(key, this.ActualThemeVariant, out object? resource) && resource is IBrush brush)
        {
            TagIcon.Foreground = brush;
        }
    }
}
