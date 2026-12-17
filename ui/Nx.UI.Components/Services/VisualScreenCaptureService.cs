// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Nx.UI.Components.Views;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Components.Services;

/// <summary>
/// <see cref="IScreenCaptureService"/> rendering PNG workspace snapshots via <see cref="RenderTargetBitmap"/>.
/// </summary>
public sealed class VisualScreenCaptureService : IScreenCaptureService
{
    private readonly Control _rootControl;
    private readonly string _captureDirectory;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="VisualScreenCaptureService"/>.</summary>
    public VisualScreenCaptureService(
        Control rootControl,
        string? captureDirectory = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(rootControl);
        _rootControl = rootControl;
        _time = time ?? TimeProvider.System;
        if (string.IsNullOrWhiteSpace(captureDirectory))
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _captureDirectory = Path.Combine(localAppData, "PPNSystems", "Nx", "captures");
        }
        else
        {
            _captureDirectory = captureDirectory;
        }
    }

    /// <summary>Number of clean captures that temporarily cloaked the outer host window.</summary>
    public int CleanCaptureWindowCloakCount { get; private set; }

    /// <inheritdoc />
    public async Task<ScreenCaptureOutcome> CaptureAsync(bool includeAppWindow, CancellationToken ct = default)
    {
        Control targetVisual = includeAppWindow
            ? _rootControl
            : (_rootControl.GetVisualDescendants().OfType<ConversationTimelineView>().FirstOrDefault() ?? _rootControl);

        int pixelWidth = Math.Max(1, (int)Math.Ceiling(targetVisual.Bounds.Width));
        int pixelHeight = Math.Max(1, (int)Math.Ceiling(targetVisual.Bounds.Height));

        Window? hostWindow = TopLevel.GetTopLevel(_rootControl) as Window;
        double originalOpacity = hostWindow?.Opacity ?? 1.0;
        if (!includeAppWindow && hostWindow is not null)
        {
            hostWindow.Opacity = 0.0;
            this.CleanCaptureWindowCloakCount++;
        }

        byte[] pngBytes;
        try
        {
            using RenderTargetBitmap bitmap = new(new PixelSize(pixelWidth, pixelHeight), new Vector(96, 96));
            bitmap.Render(targetVisual);

            using MemoryStream ms = new();
            bitmap.Save(ms, new PngBitmapEncoderOptions());
            pngBytes = ms.ToArray();

            TopLevel? topLevel = TopLevel.GetTopLevel(_rootControl);
            if (topLevel?.Clipboard is not null)
            {
                try
                {
                    await topLevel.Clipboard.SetBitmapAsync(bitmap).ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ExternalException)
                {
                    // Headless or restricted platforms may disallow bitmap clipboard writes.
                }
            }
        }
        finally
        {
            if (!includeAppWindow && hostWindow is not null)
            {
                hostWindow.Opacity = originalOpacity;
            }
        }

        _ = Directory.CreateDirectory(_captureDirectory);
        string timestamp = _time.GetUtcNow().ToLocalTime().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        string prefix = includeAppWindow ? "nx-window" : "nx-clean";
        string filePath = Path.Combine(_captureDirectory, $"{prefix}-{timestamp}.png");
        await File.WriteAllBytesAsync(filePath, pngBytes, ct).ConfigureAwait(false);

        return new ScreenCaptureOutcome(true, filePath, pngBytes.LongLength);
    }
}
