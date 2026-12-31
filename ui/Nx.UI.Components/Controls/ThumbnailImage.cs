// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Nx.UI.Components.Media;
using Nx.UI.Core.Messages;
using Nx.UI.ViewModels.Workspace.Timeline.Attachments;

namespace Nx.UI.Components.Controls;

/// <summary>
/// An <see cref="Image"/> that decodes its bytes to <see cref="DecodeWidth"/> off the UI thread (with a filling
/// stretch, large enough to cover a square of that side) and sets <see cref="Image.Source"/> only from the dispatcher thread.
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

    /// <summary>Identifies the <see cref="DecodeHeight"/> styled property.</summary>
    public static readonly StyledProperty<int> DecodeHeightProperty =
        AvaloniaProperty.Register<ThumbnailImage, int>(nameof(DecodeHeight));

    /// <summary>Identifies the <see cref="DropsFormerPicture"/> styled property.</summary>
    public static readonly StyledProperty<bool> DropsFormerPictureProperty =
        AvaloniaProperty.Register<ThumbnailImage, bool>(nameof(DropsFormerPicture));

    /// <summary>Identifies the <see cref="DecodeFailedCommand"/> styled property.</summary>
    public static readonly StyledProperty<ICommand?> DecodeFailedCommandProperty =
        AvaloniaProperty.Register<ThumbnailImage, ICommand?>(nameof(DecodeFailedCommand));

    /// <summary>Identifies the <see cref="SourceWidth"/> styled property.</summary>
    public static readonly StyledProperty<int> SourceWidthProperty =
        AvaloniaProperty.Register<ThumbnailImage, int>(nameof(SourceWidth));

    /// <summary>Identifies the <see cref="SourceHeight"/> styled property.</summary>
    public static readonly StyledProperty<int> SourceHeightProperty =
        AvaloniaProperty.Register<ThumbnailImage, int>(nameof(SourceHeight));

    /// <summary>Identifies the <see cref="ReadBytes"/> styled property.</summary>
    public static readonly StyledProperty<Func<CancellationToken, Task<byte[]?>>?> ReadBytesProperty =
        AvaloniaProperty.Register<ThumbnailImage, Func<CancellationToken, Task<byte[]?>>?>(nameof(ReadBytes));

    /// <summary>Identifies the <see cref="IsNear"/> styled property.</summary>
    public static readonly StyledProperty<bool> IsNearProperty =
        AvaloniaProperty.Register<ThumbnailImage, bool>(nameof(IsNear));

    /// <summary>Identifies the <see cref="HasReadPicture"/> property.</summary>
    public static readonly DirectProperty<ThumbnailImage, bool> HasReadPictureProperty =
        AvaloniaProperty.RegisterDirect<ThumbnailImage, bool>(nameof(HasReadPicture), static image => image.HasReadPicture);

    private bool _hasReadPicture;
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

    /// <summary>
    /// Display height, for a filling stretch over a box that is not a square of <see cref="DecodeWidth"/>; zero for a
    /// square.
    /// </summary>
    public int DecodeHeight
    {
        get => this.GetValue(DecodeHeightProperty);
        set => this.SetValue(DecodeHeightProperty, value);
    }

    /// <summary>
    /// Whether nothing is shown while new <see cref="Bytes"/> decode, for a picture whose former one is somebody
    /// else's.
    /// </summary>
    public bool DropsFormerPicture
    {
        get => this.GetValue(DropsFormerPictureProperty);
        set => this.SetValue(DropsFormerPictureProperty, value);
    }

    /// <summary>Pixel width of the picture while its <see cref="Bytes"/> are not held; keeps its place.</summary>
    public int SourceWidth
    {
        get => this.GetValue(SourceWidthProperty);
        set => this.SetValue(SourceWidthProperty, value);
    }

    /// <summary>Pixel height of the picture while its <see cref="Bytes"/> are not held.</summary>
    public int SourceHeight
    {
        get => this.GetValue(SourceHeightProperty);
        set => this.SetValue(SourceHeightProperty, value);
    }

    /// <summary>Gives the bytes of a picture that is not held; they are dropped once it is decoded.</summary>
    public Func<CancellationToken, Task<byte[]?>>? ReadBytes
    {
        get => this.GetValue(ReadBytesProperty);
        set => this.SetValue(ReadBytesProperty, value);
    }

    /// <summary>
    /// For a tile with <see cref="ReadBytes"/>: true while it is on screen or close to it, as its list says. A tile
    /// that is not reads nothing and holds no thumbnail.
    /// </summary>
    public bool IsNear
    {
        get => this.GetValue(IsNearProperty);
        set => this.SetValue(IsNearProperty, value);
    }

    /// <summary>True while the picture shown is one <see cref="ReadBytes"/> gave.</summary>
    public bool HasReadPicture
    {
        get => _hasReadPicture;
        private set => this.SetAndRaise(HasReadPictureProperty, ref _hasReadPicture, value);
    }

    /// <summary>Replaces the platform codec of <see cref="ThumbnailDecoder"/>, so that a failing decode can be produced.</summary>
    public Func<Stream, int?, Bitmap>? Codec { get; set; }

    /// <summary>Runs, with the bytes as parameter, when the current <see cref="Bytes"/> cannot be decoded.</summary>
    public ICommand? DecodeFailedCommand
    {
        get => this.GetValue(DecodeFailedCommandProperty);
        set => this.SetValue(DecodeFailedCommandProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == BytesProperty && this.DropsFormerPicture)
        {
            this.Source = null;
        }

        if (change.Property == BytesProperty || change.Property == ObjectIdProperty || change.Property == DecodeWidthProperty || change.Property == DecodeHeightProperty
            || change.Property == ReadBytesProperty || change.Property == IsNearProperty || change.Property == SourceWidthProperty || change.Property == SourceHeightProperty || change.Property == StretchProperty)
        {
            this.Refresh();
        }
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // Before attach the render scale is unknown (1.0); redo at the real scale if it differs.
        if (this.Source is null || _decodedPixelWidth != this.CurrentPixelWidth())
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
        => _placeholder.Width > 0
            ? this.Stretch.CalculateSize(availableSize, _placeholder, this.StretchDirection)
            : base.MeasureOverride(availableSize);

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
        => _placeholder.Width > 0
            ? this.Stretch.CalculateSize(finalSize, _placeholder, this.StretchDirection)
            : base.ArrangeOverride(finalSize);

    private int CurrentPixelWidth()
        => (int)Math.Ceiling(this.DecodeWidth * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0));

    private int FillWidthFor(int sourceWidth, int sourceHeight, int pixelWidth)
        => ThumbnailDecoder.FillWidth(sourceWidth, sourceHeight, pixelWidth,
            this.DecodeHeight > 0 ? (int)Math.Ceiling((double)pixelWidth * this.DecodeHeight / this.DecodeWidth) : pixelWidth);

    private void CancelPending()
    {
        CancellationTokenSource? previous = Interlocked.Exchange(ref _cts, null);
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
        Size previous = _placeholder;

        // Reserve the final footprint from the header so decoding later does not shift the layout.
        bool held = bytes is { Length: > 0 };
        if (!ImageHeader.TryReadDimensions(bytes, out int w, out int h) && !held)
        {
            (w, h) = (this.SourceWidth, this.SourceHeight);
        }

        _placeholder = w > 0 && h > 0 ? new Size(w, h) : default;
        if (previous != _placeholder)
        {
            this.InvalidateMeasure();
        }

        if (this.ReadBytes is not null && !this.IsNear)
        {
            this.Source = null;
            this.HasReadPicture = false;
            return;
        }

        // Neither a picture, nor the place of one, nor a way to read it.
        if (!held && _placeholder == default && this.ReadBytes is null)
        {
            this.Source = null;
            return;
        }

        int pixelWidth = this.CurrentPixelWidth();
        _decodedPixelWidth = held ? pixelWidth : 0;

        // A filling stretch scales by the tighter direction, so a wide picture needs more than the tile's width.
        if (this.Stretch is Stretch.UniformToFill or Stretch.Fill && _placeholder.Width > 0)
        {
            pixelWidth = this.FillWidthFor(w, h, pixelWidth);
        }

        // The key holds the width asked of the decoder, so one object never yields two sizes under one key.
        Guid objectId = this.ObjectId;
        ThumbnailKey key = new(objectId, pixelWidth);
        if (objectId != Guid.Empty && ThumbnailCache.Shared.TryGet(key, out Bitmap? cached))
        {
            this.Source = cached;
            this.HasReadPicture = !held;
            return;
        }

        if (bytes is null || bytes.Length == 0)
        {
            this.Source = null;
            if (this.ReadBytes is { } read)
            {
                CancellationTokenSource reading = new();
                _cts = reading;
                _ = this.ReadAndDecodeAsync(read, pixelWidth, objectId, reading.Token);
            }

            return;
        }

        CancellationTokenSource cts = new();
        _cts = cts;
        CancellationToken token = cts.Token;
        _ = this.DecodeAsync(bytes, pixelWidth, key, token);
    }

    // On the UI thread but for the decode. The bytes go with this method: only the thumbnail stays.
    private async Task ReadAndDecodeAsync(Func<CancellationToken, Task<byte[]?>> read, int pixelWidth, Guid objectId, CancellationToken token)
    {
        int generation = ThumbnailCache.Shared.Generation;
        try
        {
            byte[]? bytes = await read(token).ConfigureAwait(true);
            if (token.IsCancellationRequested || bytes is not { Length: > 0 })
            {
                return;
            }

            if (this.Stretch is Stretch.UniformToFill or Stretch.Fill && ImageHeader.TryReadDimensions(bytes, out int w, out int h))
            {
                pixelWidth = this.FillWidthFor(w, h, pixelWidth);
            }

            Func<Stream, int?, Bitmap>? codec = this.Codec;
            Bitmap? decoded = await Task.Run(() => ThumbnailDecoder.TryDecodeToWidth(bytes, pixelWidth, out _, codec)).ConfigureAwait(true);
            if (token.IsCancellationRequested || decoded is null)
            {
                return;
            }

            if (objectId != Guid.Empty)
            {
                ThumbnailCache.Shared.Add(new ThumbnailKey(objectId, pixelWidth), decoded, generation);
            }

            this.Source = decoded;
            this.HasReadPicture = true;
        }
        catch (OperationCanceledException)
        {
            // Superseded or detached.
        }
    }

    private async Task DecodeAsync(byte[] bytes, int pixelWidth, ThumbnailKey key, CancellationToken token)
    {
        // Taken here, on the UI thread: read on the pool thread it can make a dispatcher that thread then owns.
        Dispatcher ui = Dispatcher.UIThread;
        int generation = ThumbnailCache.Shared.Generation;
        try
        {
            Func<Stream, int?, Bitmap>? codec = this.Codec;
            (Bitmap? decoded, bool unreadable) = await Task.Run(
                () =>
                {
                    if (UndecodableImages.Contains(bytes))
                    {
                        return (null, true);
                    }

                    Bitmap? bitmap = ThumbnailDecoder.TryDecodeToWidth(bytes, pixelWidth, out bool failed, codec);
                    return (bitmap, failed);
                },
                token).ConfigureAwait(false);
            if (token.IsCancellationRequested)
            {
                return;
            }

            if (decoded is not null && key.ObjectId != Guid.Empty)
            {
                ThumbnailCache.Shared.Add(key, decoded, generation);
            }

            ui.Post(
                () =>
                {
                    if (!token.IsCancellationRequested && ReferenceEquals(this.Bytes, bytes))
                    {
                        // A failure also clears the picture of an earlier item on a recycled control.
                        this.Source = decoded;

                        // A lack of resources is not recorded: the next attach, with no Source, decodes again.
                        if (!unreadable)
                        {
                            return;
                        }

                        // Recorded here, in the same dispatcher step as the command: views read the record
                        // directly and must not see it before they are told. A superseded decode records
                        // nothing, so whoever shows these bytes next decodes them and is told.
                        UndecodableImages.Add(bytes);
                        if (this.DecodeFailedCommand is { } failed && failed.CanExecute(bytes))
                        {
                            failed.Execute(bytes);
                        }
                    }
                });
        }
        catch (OperationCanceledException)
        {
            // A newer value or detach superseded this decode.
        }
    }
}
