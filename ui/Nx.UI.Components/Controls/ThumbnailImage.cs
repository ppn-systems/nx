// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Nx.UI.Components.Media;

namespace Nx.UI.Components.Controls;

/// <summary>
/// An <see cref="Image"/> that decodes its bytes to <see cref="DecodeWidth"/> off the UI thread
/// and sets <see cref="Image.Source"/> only from the dispatcher thread.
/// </summary>
public sealed class ThumbnailImage : Image
{
    /// <summary>Identifies the <see cref="Bytes"/> styled property.</summary>
    public static readonly StyledProperty<byte[]?> BytesProperty =
        AvaloniaProperty.Register<ThumbnailImage, byte[]?>(nameof(Bytes));

    /// <summary>Identifies the <see cref="ObjectId"/> styled property.</summary>
    public static readonly StyledProperty<Guid> ObjectIdProperty =
        AvaloniaProperty.Register<ThumbnailImage, Guid>(nameof(ObjectId));

    /// <summary>Identifies the <see cref="DecodeWidth"/> styled property.</summary>
    public static readonly StyledProperty<int> DecodeWidthProperty =
        AvaloniaProperty.Register<ThumbnailImage, int>(nameof(DecodeWidth), 256);

    private CancellationTokenSource? _cts;
    private Size _placeholder;
    private int _decodedPixelWidth;

    /// <summary>Encoded image bytes.</summary>
    public byte[]? Bytes
    {
        get => this.GetValue(BytesProperty);
        set => this.SetValue(BytesProperty, value);
    }

    /// <summary>Storage object id used as the cache key; <see cref="Guid.Empty"/> disables caching.</summary>
    public Guid ObjectId
    {
        get => this.GetValue(ObjectIdProperty);
        set => this.SetValue(ObjectIdProperty, value);
    }

    /// <summary>Display width in device-independent pixels the image is decoded to.</summary>
    public int DecodeWidth
    {
        get => this.GetValue(DecodeWidthProperty);
        set => this.SetValue(DecodeWidthProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == BytesProperty || change.Property == ObjectIdProperty || change.Property == DecodeWidthProperty)
        {
            this.Refresh();
        }
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // Before attach the render scale is unknown (1.0); redo at the real scale if it differs.
        if (this.Source is null || this._decodedPixelWidth != this.CurrentPixelWidth())
        {
            this.Refresh();
        }
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        this.CancelPending();
        this.Source = null;
        base.OnDetachedFromVisualTree(e);
    }

    // The layout size always comes from the header dimensions, never from the decoded bitmap, so the
    // late arrival of a downscaled bitmap (a pixel of rounding apart) cannot re-measure the timeline.
    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
        => this._placeholder.Width > 0
            ? this.Stretch.CalculateSize(availableSize, this._placeholder, this.StretchDirection)
            : base.MeasureOverride(availableSize);

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
        => this._placeholder.Width > 0
            ? this.Stretch.CalculateSize(finalSize, this._placeholder, this.StretchDirection)
            : base.ArrangeOverride(finalSize);

    private int CurrentPixelWidth()
        => (int)Math.Ceiling(this.DecodeWidth * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0));

    private void CancelPending()
    {
        CancellationTokenSource? previous = Interlocked.Exchange(ref this._cts, null);
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }
    }

    private void Refresh()
    {
        this.CancelPending();
        byte[]? bytes = this.Bytes;
        Size previous = this._placeholder;

        // Reserve the final footprint from the header so decoding later does not shift the layout.
        this._placeholder = ThumbnailDecoder.TryReadDimensions(bytes, out int w, out int h) ? new Size(w, h) : default;
        if (previous != this._placeholder)
        {
            this.InvalidateMeasure();
        }

        if (bytes is null || bytes.Length == 0)
        {
            this.Source = null;
            return;
        }

        int pixelWidth = this.CurrentPixelWidth();
        this._decodedPixelWidth = pixelWidth;
        Guid objectId = this.ObjectId;
        ThumbnailKey key = new(objectId, pixelWidth);
        if (objectId != Guid.Empty && ThumbnailCache.Shared.TryGet(key, out Bitmap? cached))
        {
            this.Source = cached;
            return;
        }

        CancellationTokenSource cts = new();
        this._cts = cts;
        CancellationToken token = cts.Token;
        _ = this.DecodeAsync(bytes, pixelWidth, key, token);
    }

    private async Task DecodeAsync(byte[] bytes, int pixelWidth, ThumbnailKey key, CancellationToken token)
    {
        try
        {
            Bitmap? decoded = await Task.Run(() => ThumbnailDecoder.TryDecodeToWidth(bytes, pixelWidth), token).ConfigureAwait(false);
            if (decoded is null || token.IsCancellationRequested)
            {
                return;
            }

            if (key.ObjectId != Guid.Empty)
            {
                ThumbnailCache.Shared.Add(key, decoded);
            }

            Dispatcher.UIThread.Post(
                () =>
                {
                    if (!token.IsCancellationRequested && ReferenceEquals(this.Bytes, bytes))
                    {
                        this.Source = decoded;
                    }
                });
        }
        catch (OperationCanceledException)
        {
            // A newer value or detach superseded this decode.
        }
    }
}
