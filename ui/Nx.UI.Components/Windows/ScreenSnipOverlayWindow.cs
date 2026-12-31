// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Nx.UI.Components.Controls.ScreenSnip;
using Nx.UI.Core.Localization;

namespace Nx.UI.Components.Windows;

/// <summary>
/// Borderless topmost full-screen window hosting <see cref="ScreenSnipOverlayControl"/>.
/// </summary>
public sealed class ScreenSnipOverlayWindow : Window
{
    private readonly PixelRect _screenBounds;
    private readonly double _initialScaling;
    private readonly ScreenSnipOverlayControl _overlayControl;
    private readonly TaskCompletionSource<byte[]?> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _completed;

    /// <summary>Initializes a new <see cref="ScreenSnipOverlayWindow"/>.</summary>
    public ScreenSnipOverlayWindow(
        Bitmap frozenBitmap,
        PixelRect screenBounds,
        double initialScaling,
        LocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(frozenBitmap);
        ArgumentNullException.ThrowIfNull(localization);

        _screenBounds = screenBounds;
        _initialScaling = initialScaling > 0 ? initialScaling : 1.0;

        this.WindowDecorations = WindowDecorations.None;
        this.ExtendClientAreaToDecorationsHint = false;
        this.CanResize = false;
        this.Topmost = true;
        this.ShowInTaskbar = false;
        this.WindowStartupLocation = WindowStartupLocation.Manual;
        this.Position = screenBounds.Position;
        this.Width = Math.Max(1.0, screenBounds.Width / _initialScaling);
        this.Height = Math.Max(1.0, screenBounds.Height / _initialScaling);

        _overlayControl = new ScreenSnipOverlayControl(frozenBitmap, localization);
        _overlayControl.SnipConfirmed += this.OnSnipConfirmed;
        _overlayControl.SnipCancelled += this.OnSnipCancelled;
        _overlayControl.SnipSaveRequested += this.OnSnipSaveRequested;
        this.Content = _overlayControl;
    }

    /// <summary>Returns the confirmed cropped PNG bytes, or <see langword="null"/> if cancelled.</summary>
    public Task<byte[]?> WaitForResultAsync() => _tcs.Task;

    /// <inheritdoc />
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        this.Position = _screenBounds.Position;
        double scale = this.DesktopScaling > 0 ? this.DesktopScaling : _initialScaling;
        this.Width = Math.Max(1.0, _screenBounds.Width / scale);
        this.Height = Math.Max(1.0, _screenBounds.Height / scale);
        this.Activate();
        _ = _overlayControl.Focus();
    }

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        if (!_completed)
        {
            _completed = true;
            _ = _tcs.TrySetResult(null);
        }

        base.OnClosed(e);
    }

    private void OnSnipConfirmed(byte[] pngBytes)
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        _ = _tcs.TrySetResult(pngBytes);
        this.Close();
    }

    private void OnSnipCancelled()
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        _ = _tcs.TrySetResult(null);
        this.Close();
    }

    private async void OnSnipSaveRequested(byte[] pngBytes)
    {
        IStorageFile? target = await this.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = $"nx-snip-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.png",
            DefaultExtension = "png",
        }).ConfigureAwait(true);

        if (target is null)
        {
            return;
        }

        Stream stream = await target.OpenWriteAsync().ConfigureAwait(true);
        await using (stream.ConfigureAwait(true))
        {
            await stream.WriteAsync(pngBytes).ConfigureAwait(true);
            await stream.FlushAsync().ConfigureAwait(true);
        }
    }
}
