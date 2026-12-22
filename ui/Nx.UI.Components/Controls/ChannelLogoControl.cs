// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nx.UI.Components.Media;
using Nx.UI.Core.Channels;

namespace Nx.UI.Components.Controls;

/// <summary>
/// The logo of the channel whose badge is <see cref="BadgeText"/>, hidden when there is none. A square logo is clipped to
/// this control's <c>CornerRadius</c>; any other logo is shown as drawn. The control owns its <c>IsVisible</c>.
/// </summary>
public sealed class ChannelLogoControl : UserControl
{
    /// <summary>Identifies the <see cref="BadgeText"/> styled property.</summary>
    public static readonly StyledProperty<string> BadgeTextProperty =
        AvaloniaProperty.Register<ChannelLogoControl, string>(nameof(BadgeText), string.Empty);

    private readonly Image _image = new() { Stretch = Stretch.UniformToFill };
    private readonly Border _frame = new() { ClipToBounds = true };

    /// <summary>Initializes a new <see cref="ChannelLogoControl"/>.</summary>
    public ChannelLogoControl()
    {
        RenderOptions.SetBitmapInterpolationMode(_image, BitmapInterpolationMode.HighQuality);
        _frame.Child = _image;
        this.Content = _frame;
        this.UpdateLogo();
    }

    /// <summary>Channel badge text of a <see cref="ChannelPresentationTable"/> row.</summary>
    public string BadgeText
    {
        get => this.GetValue(BadgeTextProperty);
        set => this.SetValue(BadgeTextProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);

        if (change.Property == BadgeTextProperty || change.Property == CornerRadiusProperty)
        {
            this.UpdateLogo();
        }
    }

    private void UpdateLogo()
    {
        ChannelPresentation channel = ChannelPresentationTable.ForBadge(this.BadgeText);
        Bitmap? logo = ChannelLogoAssets.TryGet(channel.LogoAsset);
        _image.Source = logo;
        _frame.CornerRadius = channel.HasSquareLogo ? this.CornerRadius : default;
        this.IsVisible = logo is not null;
    }
}
