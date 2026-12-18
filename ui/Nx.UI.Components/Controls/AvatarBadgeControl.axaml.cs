// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Nx.UI.Components.Media;
using Nx.UI.Core.Text;

namespace Nx.UI.Components.Controls;

/// <summary>
/// Gradient avatar circle with initials, optional online presence indicator, and Zalo/Messenger channel badge.
/// </summary>
public sealed partial class AvatarBadgeControl : UserControl
{
    private static readonly LinearGradientBrush[] s_fallbackAvatars =
    [
        CreateGradient("#2B6CB0", "#0D9488"),
        CreateGradient("#6D28D9", "#DB2777"),
        CreateGradient("#059669", "#0D9488"),
        CreateGradient("#D97706", "#EA580C"),
        CreateGradient("#4338CA", "#2563EB"),
        CreateGradient("#BE123C", "#E11D48"),
    ];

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

    /// <summary>Identifies the <see cref="ShowAdminKey"/> styled property.</summary>
    public static readonly StyledProperty<bool> ShowAdminKeyProperty =
        AvaloniaProperty.Register<AvatarBadgeControl, bool>(nameof(ShowAdminKey));

    /// <summary>Identifies the <see cref="ImageBytes"/> styled property.</summary>
    public static readonly StyledProperty<byte[]?> ImageBytesProperty =
        AvaloniaProperty.Register<AvatarBadgeControl, byte[]?>(nameof(ImageBytes));

    /// <summary>Identifies the <see cref="AvatarBitmap"/> styled property.</summary>
    public static readonly StyledProperty<Bitmap?> AvatarBitmapProperty =
        AvaloniaProperty.Register<AvatarBadgeControl, Bitmap?>(nameof(AvatarBitmap));

    /// <summary>Identifies the <see cref="HasAvatarImage"/> styled property.</summary>
    public static readonly StyledProperty<bool> HasAvatarImageProperty =
        AvaloniaProperty.Register<AvatarBadgeControl, bool>(nameof(HasAvatarImage));

    /// <summary>Identifies the <see cref="ChannelBadgeBitmap"/> styled property.</summary>
    public static readonly StyledProperty<Bitmap?> ChannelBadgeBitmapProperty =
        AvaloniaProperty.Register<AvatarBadgeControl, Bitmap?>(nameof(ChannelBadgeBitmap));

    /// <summary>Identifies the <see cref="HasChannelBadgeImage"/> styled property.</summary>
    public static readonly StyledProperty<bool> HasChannelBadgeImageProperty =
        AvaloniaProperty.Register<AvatarBadgeControl, bool>(nameof(HasChannelBadgeImage));

    /// <summary>Identifies the <see cref="ChannelBadgeOuterSize"/> styled property.</summary>
    public static readonly StyledProperty<double> ChannelBadgeOuterSizeProperty =
        AvaloniaProperty.Register<AvatarBadgeControl, double>(nameof(ChannelBadgeOuterSize), 19.0);

    /// <summary>Identifies the <see cref="ChannelBadgeCornerRadius"/> styled property.</summary>
    public static readonly StyledProperty<CornerRadius> ChannelBadgeCornerRadiusProperty =
        AvaloniaProperty.Register<AvatarBadgeControl, CornerRadius>(nameof(ChannelBadgeCornerRadius), new CornerRadius(999));

    /// <summary>Initializes a new <see cref="AvatarBadgeControl"/>.</summary>
    public AvatarBadgeControl()
    {
        this.InitializeComponent();
        this.ActualThemeVariantChanged += this.OnActualThemeVariantChanged;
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

    /// <summary>True when a gold admin key badge should appear at the bottom-right corner of the avatar.</summary>
    public bool ShowAdminKey
    {
        get => this.GetValue(ShowAdminKeyProperty);
        set => this.SetValue(ShowAdminKeyProperty, value);
    }

    /// <summary>Optional raw image bytes for the circular avatar.</summary>
    public byte[]? ImageBytes
    {
        get => this.GetValue(ImageBytesProperty);
        set => this.SetValue(ImageBytesProperty, value);
    }

    /// <summary>Decoded bitmap rendered when <see cref="ImageBytes"/> is non-empty.</summary>
    public Bitmap? AvatarBitmap
    {
        get => this.GetValue(AvatarBitmapProperty);
        private set => this.SetValue(AvatarBitmapProperty, value);
    }

    /// <summary>True when <see cref="AvatarBitmap"/> is decoded and ready.</summary>
    public bool HasAvatarImage
    {
        get => this.GetValue(HasAvatarImageProperty);
        private set => this.SetValue(HasAvatarImageProperty, value);
    }

    /// <summary>Official channel logo bitmap resolved for <see cref="ChannelBadgeText"/>.</summary>
    public Bitmap? ChannelBadgeBitmap
    {
        get => this.GetValue(ChannelBadgeBitmapProperty);
        private set => this.SetValue(ChannelBadgeBitmapProperty, value);
    }

    /// <summary>True when an official channel logo image is available.</summary>
    public bool HasChannelBadgeImage
    {
        get => this.GetValue(HasChannelBadgeImageProperty);
        private set => this.SetValue(HasChannelBadgeImageProperty, value);
    }

    /// <summary>Outer badge container size in device-independent pixels.</summary>
    public double ChannelBadgeOuterSize
    {
        get => this.GetValue(ChannelBadgeOuterSizeProperty);
        private set => this.SetValue(ChannelBadgeOuterSizeProperty, value);
    }

    /// <summary>Corner radius matching Zalo rounded square or Facebook circle.</summary>
    public CornerRadius ChannelBadgeCornerRadius
    {
        get => this.GetValue(ChannelBadgeCornerRadiusProperty);
        private set => this.SetValue(ChannelBadgeCornerRadiusProperty, value);
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        this.UpdateAvatarBrush();
        this.UpdateChannelBadge();
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        => base.OnAttachedToVisualTree(e);

    private CancellationTokenSource? _avatarDecodeCts;

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);

        if (change.Property == InitialsProperty)
        {
            this.InitialsText.Text = this.Initials;
        }
        else if (change.Property == InitialsFontSizeProperty)
        {
            this.InitialsText.FontSize = this.InitialsFontSize;
        }
        else if (change.Property == AvatarSizeProperty)
        {
            double size = this.AvatarSize;
            this.RootGrid.Width = size;
            this.RootGrid.Height = size;
            this.UpdateChannelBadge();
        }
        else if (change.Property == IsOnlineProperty)
        {
            this.OnlineDot.IsVisible = this.IsOnline;
        }
        else if (change.Property == ShowAdminKeyProperty)
        {
            this.AdminKeyBadge.IsVisible = this.ShowAdminKey;
        }
        else if (change.Property == ColorIndexProperty)
        {
            this.UpdateAvatarBrush();
        }
        else if (change.Property == ChannelBadgeTextProperty)
        {
            this.UpdateChannelBadge();
        }
        else if (change.Property == ImageBytesProperty)
        {
            this.UpdateAvatarBitmap();
        }
    }

    private void UpdateAvatarBitmap()
    {
        CancellationTokenSource? previous = Interlocked.Exchange(ref this._avatarDecodeCts, null);
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }

        // Never show the previous source's photo while the new one decodes (recycled rows).
        this.ApplyAvatarBitmap(null);
        byte[]? bytes = this.ImageBytes;
        if (bytes is null || bytes.Length == 0)
        {
            return;
        }

        // Initials stay visible until the decoded bitmap arrives.
        int pixelWidth = (int)Math.Ceiling(this.AvatarSize * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0));
        CancellationTokenSource cts = new();
        this._avatarDecodeCts = cts;
        _ = this.DecodeAvatarAsync(bytes, pixelWidth, cts.Token);
    }

    private async Task DecodeAvatarAsync(byte[] bytes, int pixelWidth, CancellationToken token)
    {
        try
        {
            Bitmap? decoded = await Task.Run(() => ThumbnailDecoder.TryDecodeToWidth(bytes, pixelWidth), token).ConfigureAwait(false);
            if (token.IsCancellationRequested)
            {
                return;
            }

            Dispatcher.UIThread.Post(
                () =>
                {
                    if (!token.IsCancellationRequested && ReferenceEquals(this.ImageBytes, bytes))
                    {
                        this.ApplyAvatarBitmap(decoded);
                    }
                });
        }
        catch (OperationCanceledException)
        {
            // A newer avatar superseded this decode.
        }
    }

    private void ApplyAvatarBitmap(Bitmap? decoded)
    {
        bool hasImage = decoded is not null;
        this.AvatarBitmap = decoded;
        this.HasAvatarImage = hasImage;
        this.AvatarImage.Source = decoded;
        this.AvatarImage.IsVisible = hasImage;
        this.InitialsText.IsVisible = !hasImage;
    }

    private void UpdateAvatarBrush()
    {
        int index = AvatarPalette.NormalizeIndex(this.ColorIndex);
        string key = string.Create(CultureInfo.InvariantCulture, $"Nx.Avatar{index}");
        this.CircleBorder.Background = this.TryFindResource(key, this.ActualThemeVariant, out object? resource) && resource is IBrush brush
            ? brush
            : s_fallbackAvatars[index];
    }

    private static LinearGradientBrush CreateGradient(string startHex, string endHex)
        => new()
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Color.Parse(startHex), 0),
                new GradientStop(Color.Parse(endHex), 1),
            ],
        };

    private void UpdateChannelBadge()
    {
        string text = this.ChannelBadgeText;
        bool hasBadge = !string.IsNullOrEmpty(text);
        double outerSize = this.AvatarSize >= 56.0 ? 24.0 : 19.0;
        this.HasChannelBadge = hasBadge;
        this.ChannelBadgeOuterSize = outerSize;
        this.ChannelBadgeHost.IsVisible = hasBadge;
        this.ChannelBadgeHost.Width = outerSize;
        this.ChannelBadgeHost.Height = outerSize;
        this.ChannelBadgeLabel.Text = text;

        bool isZalo = string.Equals(text, "Z", StringComparison.Ordinal);
        bool isMessenger = string.Equals(text, "M", StringComparison.Ordinal)
            || string.Equals(text, "F", StringComparison.Ordinal);

        Bitmap? logo = isZalo
            ? ChannelLogoAssets.Zalo
            : (isMessenger ? ChannelLogoAssets.Facebook : null);

        bool hasLogo = logo is not null;
        CornerRadius cornerRadius = isZalo
            ? new CornerRadius(this.AvatarSize >= 56.0 ? 7.0 : 5.5)
            : new CornerRadius(999);

        this.ChannelBadgeBitmap = logo;
        this.HasChannelBadgeImage = hasLogo;
        this.ChannelBadgeCornerRadius = cornerRadius;
        this.ChannelBadgeHost.CornerRadius = cornerRadius;
        this.ChannelImageBorder.CornerRadius = cornerRadius;
        this.ChannelLogoImage.Source = logo;
        this.ChannelImageBorder.IsVisible = hasLogo;
        this.ChannelTextBorder.IsVisible = !hasLogo;

        string key = isMessenger ? "Nx.MessengerBadge" : "Nx.ZaloBadge";
        if (this.TryFindResource(key, this.ActualThemeVariant, out object? resource) && resource is IBrush brush)
        {
            this.ChannelBadgeBrush = brush;
            this.ChannelTextBorder.Background = brush;
        }
    }
}
