// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Nx.UI.Components.Media;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Text;

namespace Nx.UI.Components.Controls;

/// <summary>
/// Gradient avatar circle with initials, and optional channel badge.
/// </summary>
public sealed partial class AvatarBadgeControl : UserControl
{
    private static readonly LinearGradientBrush[] s_fallbackAvatars =
    [
        CreateGradient("#2B6CB0", "#0C857B"),
        CreateGradient("#6D28D9", "#DB2777"),
        CreateGradient("#05875F", "#0C857B"),
        CreateGradient("#B36205", "#CD4D0B"),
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

    /// <summary>Identifies the <see cref="ChannelBadgeText"/> styled property.</summary>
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

    /// <summary>External channel badge text of a <see cref="ChannelPresentationTable"/> row.</summary>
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

    /// <summary>Corner radius matching the channel logo: rounded square or circle.</summary>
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
    {
        base.OnAttachedToVisualTree(e);

        // Before attach the render scale is unknown; decode again where it asks for another width.
        if (this.ImageBytes is { Length: > 0 } && _avatarPixelWidth != this.CurrentPixelWidth())
        {
            this.UpdateAvatarBitmap();
        }
    }

    private CancellationTokenSource? _avatarDecodeCts;
    private int _avatarPixelWidth;

    // The cache is keyed by object id, which this control is not given: one id per byte array stands in for it.
    private static readonly ConditionalWeakTable<byte[], StrongBox<Guid>> s_pictureKeys = new();

    // Decodes under way: rows that show one picture and miss the cache together decode it once. A cleared cache
    // starts over, and a decode leaves this when it ends, so that nothing here holds a picture. No row cancels a
    // shared decode: one whose rows have all moved on still ends and is cached.
    private static readonly ConcurrentDictionary<(ThumbnailKey Key, int Generation), Lazy<Task<Bitmap?>>> s_decoding = new();

    /// <summary>Replaces the platform codec of <see cref="ThumbnailDecoder"/>, so that decodes can be counted.</summary>
    public Func<Stream, int?, Bitmap>? Codec { get; set; }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);

        if (change.Property == InitialsProperty)
        {
            InitialsText.Text = this.Initials;
        }
        else if (change.Property == InitialsFontSizeProperty)
        {
            InitialsText.FontSize = this.InitialsFontSize;
        }
        else if (change.Property == AvatarSizeProperty)
        {
            double size = this.AvatarSize;
            RootGrid.Width = size;
            RootGrid.Height = size;
            this.UpdateChannelBadge();
        }
        else if (change.Property == ShowAdminKeyProperty)
        {
            AdminKeyPart.IsShown = this.ShowAdminKey;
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
        CancellationTokenSource? previous = Interlocked.Exchange(ref _avatarDecodeCts, null);
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }

        byte[]? bytes = this.ImageBytes;
        if (bytes is null || bytes.Length == 0)
        {
            this.ApplyAvatarBitmap(null);
            return;
        }

        int pixelWidth = this.CurrentPixelWidth();
        _avatarPixelWidth = pixelWidth;
        ThumbnailKey key = new(s_pictureKeys.GetValue(bytes, static _ => new StrongBox<Guid>(Guid.NewGuid())).Value, pixelWidth);
        if (ThumbnailCache.Shared.TryGet(key, out Bitmap? cached))
        {
            this.ApplyAvatarBitmap(cached);
            return;
        }

        // Never show the previous source's photo while the new one decodes (recycled rows): initials until then.
        this.ApplyAvatarBitmap(null);
        CancellationTokenSource cts = new();
        _avatarDecodeCts = cts;
        _ = this.DecodeAvatarAsync(bytes, key, cts.Token);
    }

    private int CurrentPixelWidth()
        => (int)Math.Ceiling(this.AvatarSize * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0));

    private async Task DecodeAvatarAsync(byte[] bytes, ThumbnailKey key, CancellationToken token)
    {
        // Taken here, on the UI thread: read on the pool thread it can make a dispatcher that thread then owns.
        Dispatcher ui = Dispatcher.UIThread;
        Bitmap? decoded = await DecodeOnceAsync(bytes, key, this.Codec).ConfigureAwait(false);
        if (token.IsCancellationRequested)
        {
            return;
        }

        ui.Post(
            () =>
            {
                if (!token.IsCancellationRequested && ReferenceEquals(this.ImageBytes, bytes))
                {
                    this.ApplyAvatarBitmap(decoded);
                }
            });
    }

    private static Task<Bitmap?> DecodeOnceAsync(byte[] bytes, ThumbnailKey key, Func<Stream, int?, Bitmap>? codec)
    {
        (ThumbnailKey Key, int Generation) job = (key, ThumbnailCache.Shared.Generation);
        return s_decoding.GetOrAdd(
            job,
            static (job, source) => new Lazy<Task<Bitmap?>>(() => Task.Run(() =>
            {
                try
                {
                    Bitmap? decoded = ThumbnailDecoder.TryDecodeToWidth(source.Bytes, job.Key.Width, out _, source.Codec);
                    // Kept also when every control has moved on: the next to show the picture has it at once.
                    if (decoded is not null)
                    {
                        ThumbnailCache.Shared.Add(job.Key, decoded, job.Generation);
                    }

                    return decoded;
                }
                finally
                {
                    _ = s_decoding.TryRemove(job, out _);
                }
            })),
            (Bytes: bytes, Codec: codec)).Value;
    }

    private void ApplyAvatarBitmap(Bitmap? decoded)
    {
        bool hasImage = decoded is not null;
        this.AvatarBitmap = decoded;
        this.HasAvatarImage = hasImage;
        AvatarImage.Source = decoded;
        AvatarImage.IsVisible = hasImage;
        InitialsText.IsVisible = !hasImage;
    }

    private void UpdateAvatarBrush()
    {
        int index = AvatarPalette.NormalizeIndex(this.ColorIndex);
        string key = string.Create(CultureInfo.InvariantCulture, $"Nx.Avatar{index}");
        CircleBorder.Background = this.TryFindResource(key, this.ActualThemeVariant, out object? resource) && resource is IBrush brush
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

        ChannelPresentation channel = ChannelPresentationTable.ForBadge(text);
        Bitmap? logo = ChannelLogoAssets.TryGet(channel.LogoAsset);

        bool hasLogo = logo is not null;
        CornerRadius cornerRadius = channel.HasSquareLogo
            ? new CornerRadius(this.AvatarSize >= 56.0 ? 7.0 : 5.5)
            : new CornerRadius(999);

        this.ChannelBadgeBitmap = logo;
        this.HasChannelBadgeImage = hasLogo;
        this.ChannelBadgeCornerRadius = cornerRadius;

        // A recycled row can change channel, so a row without a brush must clear the previous one.
        IBrush? brush = channel.BadgeBrushKey.Length > 0
            && this.TryFindResource(channel.BadgeBrushKey, this.ActualThemeVariant, out object? resource)
                ? resource as IBrush
                : null;
        this.ChannelBadgeBrush = brush;

        // Last: what the badge binds to is set when it is built.
        ChannelBadgePart.IsShown = hasBadge;
    }
}
