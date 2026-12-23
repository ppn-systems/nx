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
/// Colored 38x42 folded-corner file-type badge rendering a category swatch and extension label, image glyph, or play icon.
/// </summary>
public sealed partial class FileTypeBadgeControl : UserControl
{
    private static readonly SolidColorBrush[] s_fallbackBrushes =
    [
        new SolidColorBrush(Color.Parse("#EA1A1C")),
        new SolidColorBrush(Color.Parse("#2A78CD")),
        new SolidColorBrush(Color.Parse("#0B7EB2")),
        new SolidColorBrush(Color.Parse("#12883E")),
        new SolidColorBrush(Color.Parse("#7C3AED")),
        new SolidColorBrush(Color.Parse("#B36205")),
        new SolidColorBrush(Color.Parse("#4B5563")),
        new SolidColorBrush(Color.Parse("#30837B")),
    ];

    /// <summary>Identifies the <see cref="BadgeKind"/> styled property (<c>0..7</c>).</summary>
    public static readonly StyledProperty<int> BadgeKindProperty =
        AvaloniaProperty.Register<FileTypeBadgeControl, int>(nameof(BadgeKind), 6);

    /// <summary>Identifies the <see cref="BadgeText"/> styled property.</summary>
    public static readonly StyledProperty<string> BadgeTextProperty =
        AvaloniaProperty.Register<FileTypeBadgeControl, string>(nameof(BadgeText), "FILE");

    /// <summary>Initializes a new <see cref="FileTypeBadgeControl"/>.</summary>
    public FileTypeBadgeControl()
    {
        this.InitializeComponent();
        this.UpdateVisualState();
    }

    /// <summary>File-type palette index (<c>0..7</c>).</summary>
    public int BadgeKind
    {
        get => this.GetValue(BadgeKindProperty);
        set => this.SetValue(BadgeKindProperty, value);
    }

    /// <summary>Short uppercase extension text shown when <see cref="BadgeKind"/> is not video (<c>4</c>) or image (<c>7</c>).</summary>
    public string BadgeText
    {
        get => this.GetValue(BadgeTextProperty);
        set => this.SetValue(BadgeTextProperty, value);
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        this.UpdateVisualState();
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        ArgumentNullException.ThrowIfNull(change);
        if (change.Property == BadgeKindProperty
            || change.Property == BadgeTextProperty)
        {
            this.UpdateVisualState();
        }
    }

    private void UpdateVisualState()
    {
        int normalized = AvatarPalette.NormalizeIndex(this.BadgeKind, s_fallbackBrushes.Length);
        string resourceKey = string.Create(CultureInfo.InvariantCulture, $"Nx.FileBadge{normalized}");
        IBrush brush = this.TryFindResource(resourceKey, this.ActualThemeVariant, out object? resource) && resource is IBrush themedBrush
            ? themedBrush
            : s_fallbackBrushes[normalized];

        BadgeBorder.Background = brush;
        bool isVideo = normalized == 4;
        bool isImage = normalized == 7;
        ImageIcon.IsVisible = isImage;
        PlayIcon.IsVisible = isVideo;
        BadgeLabel.IsVisible = !isVideo && !isImage;
        BadgeLabel.Text = string.IsNullOrWhiteSpace(this.BadgeText) ? "FILE" : this.BadgeText;
    }
}
