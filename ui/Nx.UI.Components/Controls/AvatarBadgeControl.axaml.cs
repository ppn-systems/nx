// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Nx.UI.Components.Controls;

/// <summary>
/// Gradient avatar circle with initials, optional online presence indicator, and Zalo/Messenger channel badge.
/// </summary>
public sealed partial class AvatarBadgeControl : UserControl
{
    /// <summary>Identifies the <see cref="Initials"/> styled property.</summary>
    public static readonly StyledProperty<string> InitialsProperty =
        AvaloniaProperty.Register<AvatarBadgeControl, string>(nameof(Initials), "NX");

    /// <summary>Identifies the <see cref="ColorIndex"/> styled property (<c>0..5</c>).</summary>
    public static readonly StyledProperty<int> ColorIndexProperty =
        AvaloniaProperty.Register<AvatarBadgeControl, int>(nameof(ColorIndex));

    /// <summary>Identifies the <see cref="AvatarSize"/> styled property.</summary>
    public static readonly StyledProperty<double> AvatarSizeProperty =
        AvaloniaProperty.Register<AvatarBadgeControl, double>(nameof(AvatarSize), 42.0);

    /// <summary>Identifies the <see cref="InitialsFontSize"/> styled property.</summary>
    public static readonly StyledProperty<double> InitialsFontSizeProperty =
        AvaloniaProperty.Register<AvatarBadgeControl, double>(nameof(InitialsFontSize), 14.0);

    /// <summary>Identifies the <see cref="IsOnline"/> styled property.</summary>
    public static readonly StyledProperty<bool> IsOnlineProperty =
        AvaloniaProperty.Register<AvatarBadgeControl, bool>(nameof(IsOnline));

    /// <summary>Identifies the <see cref="ChannelBadgeText"/> styled property (<c>Z</c> or <c>M</c>).</summary>
    public static readonly StyledProperty<string> ChannelBadgeTextProperty =
        AvaloniaProperty.Register<AvatarBadgeControl, string>(nameof(ChannelBadgeText), string.Empty);

    /// <summary>Identifies the <see cref="HasChannelBadge"/> styled property.</summary>
    public static readonly StyledProperty<bool> HasChannelBadgeProperty =
        AvaloniaProperty.Register<AvatarBadgeControl, bool>(nameof(HasChannelBadge));

    /// <summary>Identifies the <see cref="ChannelBadgeBrush"/> styled property.</summary>
    public static readonly StyledProperty<IBrush?> ChannelBadgeBrushProperty =
        AvaloniaProperty.Register<AvatarBadgeControl, IBrush?>(nameof(ChannelBadgeBrush));

    /// <summary>Initializes a new <see cref="AvatarBadgeControl"/>.</summary>
    public AvatarBadgeControl()
    {
        this.InitializeComponent();
        this.UpdateAvatarBrush();
        this.UpdateChannelBadge();
    }

    /// <summary>Avatar initials.</summary>
    public string Initials
    {
        get => this.GetValue(InitialsProperty);
        set => this.SetValue(InitialsProperty, value);
    }

    /// <summary>Deterministic avatar palette index (<c>0..5</c>).</summary>
    public int ColorIndex
    {
        get => this.GetValue(ColorIndexProperty);
        set => this.SetValue(ColorIndexProperty, value);
    }

    /// <summary>Diameter of the avatar circle in device-independent pixels.</summary>
    public double AvatarSize
    {
        get => this.GetValue(AvatarSizeProperty);
        set => this.SetValue(AvatarSizeProperty, value);
    }

    /// <summary>Font size for the initials text.</summary>
    public double InitialsFontSize
    {
        get => this.GetValue(InitialsFontSizeProperty);
        set => this.SetValue(InitialsFontSizeProperty, value);
    }

    /// <summary>Whether to render the green online presence dot.</summary>
    public bool IsOnline
    {
        get => this.GetValue(IsOnlineProperty);
        set => this.SetValue(IsOnlineProperty, value);
    }

    /// <summary>Single-letter external channel badge (<c>Z</c> or <c>M</c>).</summary>
    public string ChannelBadgeText
    {
        get => this.GetValue(ChannelBadgeTextProperty);
        set => this.SetValue(ChannelBadgeTextProperty, value);
    }

    /// <summary>True when <see cref="ChannelBadgeText"/> is non-empty.</summary>
    public bool HasChannelBadge
    {
        get => this.GetValue(HasChannelBadgeProperty);
        private set => this.SetValue(HasChannelBadgeProperty, value);
    }

    /// <summary>Resolved brush for the external channel badge.</summary>
    public IBrush? ChannelBadgeBrush
    {
        get => this.GetValue(ChannelBadgeBrushProperty);
        private set => this.SetValue(ChannelBadgeBrushProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);

        if (change.Property == ColorIndexProperty)
        {
            this.UpdateAvatarBrush();
        }
        else if (change.Property == ChannelBadgeTextProperty)
        {
            this.UpdateChannelBadge();
        }
    }

    private void UpdateAvatarBrush()
    {
        int index = Math.Abs(this.ColorIndex) % 6;
        string key = string.Create(CultureInfo.InvariantCulture, $"Nx.Avatar{index}");
        if (this.TryFindResource(key, this.ActualThemeVariant, out object? resource) && resource is IBrush brush)
        {
            this.CircleBorder.Background = brush;
        }
    }

    private void UpdateChannelBadge()
    {
        string text = this.ChannelBadgeText;
        this.HasChannelBadge = !string.IsNullOrEmpty(text);

        string key = string.Equals(text, "M", StringComparison.Ordinal) ? "Nx.MessengerBadge" : "Nx.ZaloBadge";
        if (this.TryFindResource(key, this.ActualThemeVariant, out object? resource) && resource is IBrush brush)
        {
            this.ChannelBadgeBrush = brush;
        }
    }
}
