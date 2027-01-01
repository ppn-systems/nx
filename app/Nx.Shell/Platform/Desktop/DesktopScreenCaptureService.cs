// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nx.UI.Components.Windows;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Storage;

namespace Nx.Shell.Platform.Desktop;

/// <summary>
/// Desktop <see cref="IScreenCaptureService"/> supporting interactive region selection, resize, move,
/// and red annotations on top of a frozen physical screen snapshot (with optional Nx window cloaking).
/// </summary>
public sealed partial class DesktopScreenCaptureService : IScreenCaptureService
{
    private const int Srccopy = 0x00CC0020;

    private readonly Func<Window?> _windowProvider;
    private readonly LocalizationService _loc;
    private readonly string _captureDirectory;
    private readonly TimeProvider _time;
    private bool _isCapturing;

    /// <summary>Initializes a new <see cref="DesktopScreenCaptureService"/>.</summary>
    public DesktopScreenCaptureService(
        Func<Window?> windowProvider,
        LocalizationService localization,
        string? captureDirectory = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(windowProvider);
        ArgumentNullException.ThrowIfNull(localization);

        _windowProvider = windowProvider;
        _loc = localization;
        _time = time ?? TimeProvider.System;
        _captureDirectory = string.IsNullOrWhiteSpace(captureDirectory)
            ? ClientStoragePaths.CapturesDirectory
            : captureDirectory;
    }

    /// <inheritdoc />
    public async Task<ScreenCaptureOutcome> CaptureAsync(bool includeAppWindow, CancellationToken ct = default)
    {
        if (_isCapturing)
        {
            return new ScreenCaptureOutcome(false, string.Empty, 0);
        }

        _isCapturing = true;
        Window? hostWindow = _windowProvider();
        double originalOpacity = hostWindow?.Opacity ?? 1.0;

        try
        {
            if (!includeAppWindow && hostWindow is not null)
            {
                hostWindow.Opacity = 0.0;
                await Task.Delay(140, ct).ConfigureAwait(true);
            }

            if (OperatingSystem.IsMacOS())
            {
                return await this.CaptureMacInteractiveAsync(includeAppWindow, ct).ConfigureAwait(true);
            }

            if (!OperatingSystem.IsWindows())
            {
                return new ScreenCaptureOutcome(false, string.Empty, 0);
            }

            (PixelRect screenBounds, double scaling) = ResolveTargetScreen(hostWindow);
            using WriteableBitmap? frozenScreen = CaptureWindowsDesktopRegion(screenBounds);
            if (frozenScreen is null)
            {
                return new ScreenCaptureOutcome(false, string.Empty, 0);
            }

            ScreenSnipOverlayWindow overlay = new(frozenScreen, screenBounds, scaling, _loc);
            overlay.Show();
            byte[]? croppedPng = await overlay.WaitForResultAsync().ConfigureAwait(true);
            if (croppedPng is not { Length: > 0 })
            {
                return new ScreenCaptureOutcome(false, string.Empty, 0);
            }

            _ = Directory.CreateDirectory(_captureDirectory);
            string timestamp = _time.GetUtcNow().ToLocalTime().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            string prefix = includeAppWindow ? "nx-snip-window" : "nx-snip-clean";
            string filePath = Path.Combine(_captureDirectory, $"{prefix}-{timestamp}.png");
            await File.WriteAllBytesAsync(filePath, croppedPng, ct).ConfigureAwait(true);

            if (hostWindow?.Clipboard is not null)
            {
                try
                {
                    using MemoryStream ms = new(croppedPng, writable: false);
                    using Bitmap clipboardBitmap = new(ms);
                    await hostWindow.Clipboard.SetBitmapAsync(clipboardBitmap).ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is ArgumentException
                                           or InvalidOperationException
                                           or NotSupportedException
                                           or ExternalException)
                {
                    // Ignore clipboard lock contention.
                }
            }

            return new ScreenCaptureOutcome(true, filePath, croppedPng.LongLength);
        }
        finally
        {
            if (!includeAppWindow && hostWindow is not null)
            {
                hostWindow.Opacity = originalOpacity;
                hostWindow.Activate();
            }

            _isCapturing = false;
        }
    }

    private async Task<ScreenCaptureOutcome> CaptureMacInteractiveAsync(bool includeAppWindow, CancellationToken ct)
    {
        _ = Directory.CreateDirectory(_captureDirectory);
        string timestamp = _time.GetUtcNow().ToLocalTime().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        string prefix = includeAppWindow ? "nx-snip-window" : "nx-snip-clean";
        string filePath = Path.Combine(_captureDirectory, $"{prefix}-{timestamp}.png");

        ProcessStartInfo psi = new("/usr/sbin/screencapture")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add("-x");
        psi.ArgumentList.Add(filePath);

        using Process? process = Process.Start(psi);
        if (process is null)
        {
            return new ScreenCaptureOutcome(false, string.Empty, 0);
        }

        await process.WaitForExitAsync(ct).ConfigureAwait(true);
        if (!File.Exists(filePath))
        {
            return new ScreenCaptureOutcome(false, string.Empty, 0);
        }

        long length = new FileInfo(filePath).Length;
        return length > 0
            ? new ScreenCaptureOutcome(true, filePath, length)
            : new ScreenCaptureOutcome(false, string.Empty, 0);
    }

    private static (PixelRect Bounds, double Scaling) ResolveTargetScreen(Window? hostWindow)
    {
        if (hostWindow?.Screens is { } screens)
        {
            if (OperatingSystem.IsWindows() && NativeMethods.GetCursorPos(out Win32Point cursor))
            {
                Screen? cursorScreen = screens.ScreenFromPoint(new PixelPoint(cursor.X, cursor.Y));
                if (cursorScreen is not null)
                {
                    return (cursorScreen.Bounds, cursorScreen.Scaling);
                }
            }

            Screen? windowScreen = screens.ScreenFromWindow(hostWindow) ?? screens.Primary;
            if (windowScreen is not null)
            {
                return (windowScreen.Bounds, windowScreen.Scaling);
            }
        }

        return (new PixelRect(0, 0, 1920, 1080), 1.0);
    }

    private static unsafe WriteableBitmap? CaptureWindowsDesktopRegion(PixelRect bounds)
    {
        int width = Math.Max(1, bounds.Width);
        int height = Math.Max(1, bounds.Height);

        nint desktopDc = NativeMethods.GetDC(nint.Zero);
        if (desktopDc == nint.Zero)
        {
            return null;
        }

        nint memDc = nint.Zero;
        nint dibSection = nint.Zero;
        nint oldObject = nint.Zero;

        try
        {
            memDc = NativeMethods.CreateCompatibleDC(desktopDc);
            if (memDc == nint.Zero)
            {
                return null;
            }

            BitmapInfoHeader header = new()
            {
                Size = Marshal.SizeOf<BitmapInfoHeader>(),
                Width = width,
                Height = -height, // top-down DIB
                Planes = 1,
                BitCount = 32,
                Compression = 0, // BI_RGB
            };

            dibSection = NativeMethods.CreateDIBSection(memDc, ref header, 0, out nint pixelBits, nint.Zero, 0);
            if (dibSection == nint.Zero || pixelBits == nint.Zero)
            {
                return null;
            }

            oldObject = NativeMethods.SelectObject(memDc, dibSection);
            if (!NativeMethods.BitBlt(memDc, 0, 0, width, height, desktopDc, bounds.X, bounds.Y, Srccopy))
            {
                return null;
            }

            WriteableBitmap bitmap = new(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using ILockedFramebuffer locked = bitmap.Lock();
            int byteCount = width * height * 4;
            if (locked.RowBytes == width * 4)
            {
                Buffer.MemoryCopy((void*)pixelBits, (void*)locked.Address, (long)locked.RowBytes * height, byteCount);
            }
            else
            {
                int srcStride = width * 4;
                for (int y = 0; y < height; y++)
                {
                    Buffer.MemoryCopy(
                        (byte*)pixelBits + (y * srcStride),
                        (byte*)locked.Address + (y * locked.RowBytes),
                        locked.RowBytes,
                        srcStride);
                }
            }

            return bitmap;
        }
        finally
        {
            if (oldObject != nint.Zero && memDc != nint.Zero)
            {
                _ = NativeMethods.SelectObject(memDc, oldObject);
            }

            if (dibSection != nint.Zero)
            {
                _ = NativeMethods.DeleteObject(dibSection);
            }

            if (memDc != nint.Zero)
            {
                _ = NativeMethods.DeleteDC(memDc);
            }

            _ = NativeMethods.ReleaseDC(nint.Zero, desktopDc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Win32Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    private static partial class NativeMethods
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool GetCursorPos(out Win32Point lpPoint);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("user32.dll")]
        public static partial nint GetDC(nint hWnd);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("user32.dll")]
        public static partial int ReleaseDC(nint hWnd, nint hDC);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("gdi32.dll")]
        public static partial nint CreateCompatibleDC(nint hdc);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool DeleteDC(nint hdc);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("gdi32.dll")]
        public static partial nint CreateDIBSection(
            nint hdc,
            ref BitmapInfoHeader pbmi,
            uint usage,
            out nint ppvBits,
            nint hSection,
            uint offset);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("gdi32.dll")]
        public static partial nint SelectObject(nint hdc, nint h);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool DeleteObject(nint ho);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool BitBlt(
            nint hdc,
            int x,
            int y,
            int cx,
            int cy,
            nint hdcSrc,
            int x1,
            int y1,
            int rop);
    }
}
