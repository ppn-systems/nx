// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Media;
using Nx.UI.ViewModels.Workspace.SharedMedia;

namespace Nx.UI.Components.Views.SharedMedia;

/// <summary>
/// Dark Zalo-style Photo Viewer with fit-to-stage rendering, zoom, drag-to-pan,
/// 90-degree rotation, keyboard navigation, and date-grouped filmstrip.
/// </summary>
public sealed partial class PhotoViewerView : UserControl
{
    // Two rows of tiles beyond what is on screen are made ready.
    private const double TileMargin = 170.0;

    private readonly RotateTransform _rotateTransform = new(0.0);
    // The decoded pictures of the one shown and its neighbours, and nothing else.
    private readonly Dictionary<byte[], Bitmap?> _decoded = [];
    private readonly HashSet<byte[]> _decoding = [];
    private PhotoViewerViewModel? _viewModel;
    private PhotoFilmstripItemViewModel? _observedPhoto;
    // Selected but not yet brought into sight: its tile is not laid out, or the strip is collapsed.
    private PhotoFilmstripItemViewModel? _toReveal;
    private bool _isPanning;
    private Point _panStartPoint;
    private Vector _panStartOffset;

    /// <summary>Replaces the decoder, so that a test can count the decodes and hold one back.</summary>
    public Func<byte[], Bitmap?> Decoder { get; set; } = ThumbnailDecoder.TryDecodeFull;

    /// <summary>Initializes a new <see cref="PhotoViewerView"/>.</summary>
    public PhotoViewerView()
    {
        this.InitializeComponent();
        ImageTransformHost.LayoutTransform = _rotateTransform;

        this.DataContextChanged += this.OnDataContextChanged;
        this.DetachedFromVisualTree += this.OnDetachedFromVisualTree;
        this.AttachedToVisualTree += this.OnAttachedToVisualTree;
        StageViewportHost.SizeChanged += this.OnStageViewportSizeChanged;
        this.KeyDown += this.OnViewerKeyDown;
        // After every layout pass: the strip was scrolled, filled, resized or shown.
        FilmstripScroller.LayoutUpdated += this.OnFilmstripLayoutUpdated;
    }

    // Says of each tile whether it is on screen or close to it, so that only those are read from the device.
    private void OnFilmstripLayoutUpdated(object? sender, EventArgs e)
    {
        // The tiles are judged where the strip ends up, not where it passes on the way there.
        if (this.RevealSelectedTile())
        {
            return;
        }

        double height = FilmstripScroller.Bounds.Height;
        foreach (ThumbnailImage tile in FilmstripScroller.GetVisualDescendants().OfType<ThumbnailImage>())
        {
            // The frame of the tile: the picture itself has no size while it is empty.
            if (tile.GetVisualParent() is { } frame && frame.TranslatePoint(default, FilmstripScroller) is { } at)
            {
                tile.IsNear = height > 0 && at.Y + frame.Bounds.Height >= -TileMargin && at.Y <= height + TileMargin;
            }
        }
    }

    // Once for each selection, so that a strip scrolled by hand stays where it was put. True when the strip moved.
    private bool RevealSelectedTile()
    {
        if (_toReveal is null || !FilmstripScroller.IsEffectivelyVisible || FilmstripScroller.Viewport.Height <= 0)
        {
            return false;
        }

        // The frame brought into sight is the border around the tile: its selection ring is part of it.
        ThumbnailImage? tile = FilmstripScroller.GetVisualDescendants().OfType<ThumbnailImage>()
            .FirstOrDefault(t => ReferenceEquals(t.DataContext, _toReveal));
        if (tile?.GetVisualParent()?.GetVisualParent() is not Control { Bounds.Height: > 0 } frame)
        {
            return false;
        }

        _toReveal = null;
        Vector before = FilmstripScroller.Offset;
        // Moves only as far as needed, and not at all for a tile that is in sight. Nothing is animated.
        frame.BringIntoView();
        return FilmstripScroller.Offset != before;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        _viewModel?.PropertyChanged -= this.OnViewModelPropertyChanged;
        _observedPhoto?.PropertyChanged -= this.OnSelectedPhotoPropertyChanged;

        _viewModel = this.DataContext as PhotoViewerViewModel;
        _viewModel?.PropertyChanged += this.OnViewModelPropertyChanged;

        this.HookSelectedPhoto(_viewModel?.SelectedPhoto);
        this.ShowSelected();
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        // Once, whether or not it was detached before.
        _viewModel.PropertyChanged -= this.OnViewModelPropertyChanged;
        _viewModel.PropertyChanged += this.OnViewModelPropertyChanged;
        this.HookSelectedPhoto(_viewModel.SelectedPhoto);
        this.ShowSelected();
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _viewModel?.PropertyChanged -= this.OnViewModelPropertyChanged;
        _observedPhoto?.PropertyChanged -= this.OnSelectedPhotoPropertyChanged;
        _decoded.Clear();
        _decoding.Clear();
        ViewerImage.Source = null;
    }

    // Shows the selected picture once it is decoded, and decodes it and its neighbours off the UI thread.
    private void ShowSelected()
    {
        List<byte[]> wanted = [];
        if (_viewModel is { SelectedPhoto: { } selected })
        {
            IReadOnlyList<PhotoFilmstripItemViewModel> photos = _viewModel.AllPhotos;
            int index = 0;
            while (index < photos.Count && !ReferenceEquals(photos[index], selected))
            {
                index++;
            }

            // The one shown first, so that it is the first to be ready.
            foreach (int i in new[] { index, index + 1, index - 1 })
            {
                if (i >= 0 && i < photos.Count && photos[i].ImageBytes is { Length: > 0 } bytes)
                {
                    wanted.Add(bytes);
                }
            }
        }

        foreach (byte[] stale in _decoded.Keys.Where(bytes => !wanted.Contains(bytes)).ToList())
        {
            _ = _decoded.Remove(stale);
        }

        _ = _decoding.RemoveWhere(bytes => !wanted.Contains(bytes));
        byte[]? shown = _viewModel?.SelectedPhoto?.ImageBytes;
        ViewerImage.Source = shown is not null ? _decoded.GetValueOrDefault(shown) : null;
        this.SyncImagePresentation();

        foreach (byte[] bytes in wanted)
        {
            if (!_decoded.ContainsKey(bytes) && _decoding.Add(bytes))
            {
                _ = this.DecodeAsync(bytes);
            }
        }
    }

    private async Task DecodeAsync(byte[] bytes)
    {
        Func<byte[], Bitmap?> decoder = this.Decoder;
        // Continues on the UI thread.
        Bitmap? bitmap = await Task.Run(() => decoder(bytes)).ConfigureAwait(true);

        // An answer for a picture that is no longer wanted is dropped.
        if (_decoding.Remove(bytes))
        {
            _decoded[bytes] = bitmap;
            this.ShowSelected();
        }
    }

    private void OnStageViewportSizeChanged(object? sender, SizeChangedEventArgs e)
        => this.SyncImagePresentation();

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(PhotoViewerViewModel.SelectedPhoto), StringComparison.Ordinal))
        {
            this.HookSelectedPhoto(_viewModel?.SelectedPhoto);
            this.ShowSelected();
        }
        else if (string.Equals(e.PropertyName, nameof(PhotoViewerViewModel.ZoomScale), StringComparison.Ordinal)
                 || string.Equals(e.PropertyName, nameof(PhotoViewerViewModel.RotationDegrees), StringComparison.Ordinal))
        {
            this.SyncImagePresentation();
        }
    }

    private void HookSelectedPhoto(PhotoFilmstripItemViewModel? photo)
    {
        _observedPhoto?.PropertyChanged -= this.OnSelectedPhotoPropertyChanged;
        if (!ReferenceEquals(photo, _observedPhoto))
        {
            _toReveal = photo;
        }

        _observedPhoto = photo;
        _observedPhoto?.PropertyChanged += this.OnSelectedPhotoPropertyChanged;
    }

    private void OnSelectedPhotoPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(PhotoFilmstripItemViewModel.ImageBytes), StringComparison.Ordinal))
        {
            this.ShowSelected();
        }
    }

    private void SyncImagePresentation()
    {
        if (_viewModel is null)
        {
            _rotateTransform.Angle = 0.0;
            ViewerImage.Width = double.NaN;
            ViewerImage.Height = double.NaN;
            ImageStageScroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            ImageStageScroller.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            return;
        }

        double rotation = _viewModel.RotationDegrees;
        double zoom = _viewModel.ZoomScale;
        _rotateTransform.Angle = rotation;

        bool isZoomed = zoom > 1.001;
        ScrollBarVisibility scrollMode = isZoomed ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        ImageStageScroller.HorizontalScrollBarVisibility = scrollMode;
        ImageStageScroller.VerticalScrollBarVisibility = scrollMode;

        if (!isZoomed)
        {
            ImageStageScroller.Offset = Vector.Zero;
        }

        if (ViewerImage.Source is Bitmap bmp)
        {
            double bmpW = Math.Max(1.0, bmp.Size.Width);
            double bmpH = Math.Max(1.0, bmp.Size.Height);
            double availW = Math.Max(120.0, StageViewportHost.Bounds.Width - 48.0);
            double availH = Math.Max(120.0, StageViewportHost.Bounds.Height - 48.0);

            int normalizedQuarterTurns = (((int)Math.Round(rotation / 90.0) % 4) + 4) % 4;
            bool isQuarterRotated = normalizedQuarterTurns is 1 or 3;
            double fitW = isQuarterRotated ? availH : availW;
            double fitH = isQuarterRotated ? availW : availH;

            double fitScale = Math.Min(1.0, Math.Min(fitW / bmpW, fitH / bmpH));
            ViewerImage.Width = Math.Max(1.0, Math.Round(bmpW * fitScale * zoom));
            ViewerImage.Height = Math.Max(1.0, Math.Round(bmpH * fitScale * zoom));
        }
        else
        {
            ViewerImage.Width = double.NaN;
            ViewerImage.Height = double.NaN;
        }
    }

    private void OnStagePointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        if (e.Delta.Y > 0)
        {
            _viewModel.ZoomInCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Delta.Y < 0)
        {
            _viewModel.ZoomOutCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnStagePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_viewModel is null || _viewModel.ZoomScale <= 1.001)
        {
            return;
        }

        if (e.GetCurrentPoint(ImageStageScroller).Properties.IsLeftButtonPressed)
        {
            _isPanning = true;
            _panStartPoint = e.GetPosition(StageViewportHost);
            _panStartOffset = ImageStageScroller.Offset;
            e.Pointer.Capture(ImageStageScroller);
        }
    }

    private void OnStagePointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isPanning)
        {
            return;
        }

        Point current = e.GetPosition(StageViewportHost);
        Vector delta = _panStartPoint - current;
        ImageStageScroller.Offset = _panStartOffset + delta;
    }

    private void OnStagePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isPanning)
        {
            return;
        }

        _isPanning = false;
        e.Pointer.Capture(null);
    }

    private void OnStageDoubleTapped(object? sender, TappedEventArgs e)
    {
        _ = sender;
        _ = e;
        _viewModel?.ToggleDoubleTapZoom();
    }

    private void OnViewerKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        bool hasCtrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);

        if (e.Key == Key.Escape)
        {
            _viewModel.CloseCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Left or Key.Up)
        {
            _viewModel.PreviousPhotoCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Right or Key.Down)
        {
            _viewModel.NextPhotoCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Add or Key.OemPlus)
        {
            _viewModel.ZoomInCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Subtract or Key.OemMinus)
        {
            _viewModel.ZoomOutCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key is Key.D0 or Key.NumPad0)
        {
            _viewModel.ResetZoomCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (hasCtrl && e.Key == Key.C)
        {
            _ = _viewModel.CopyImageCommand.ExecuteAsync(null);
            e.Handled = true;
            return;
        }

        if (hasCtrl && e.Key == Key.S)
        {
            _ = _viewModel.SaveImageCommand.ExecuteAsync(null);
            e.Handled = true;
        }
    }
}
