// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Threading;
using Nx.Shell.Platform.ContentProtection.Abstractions.Abstractions;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.Shell.Platform.ContentProtection;

/// <summary>Desktop <see cref="IContentProtectionService"/> over a per-OS <see cref="IWindowCaptureExclusion"/>.</summary>
internal sealed class DesktopContentProtectionService : IContentProtectionService
{
    private const string WindowsDescriptor = "HWND";
    private const string MacDescriptor = "NSWindow";

    private readonly Func<(string Descriptor, nint Handle)?> _handleProvider;
    private readonly IWindowCaptureExclusion _exclusion;
    private readonly Action<Action> _runOnUiThread;
    private readonly Lock _gate = new();
    private bool _desired;

    /// <summary>Creates the service over the main-window provider.</summary>
    public DesktopContentProtectionService(Func<Window?> windowProvider, IWindowCaptureExclusion exclusion)
        : this(() => DescribeHandle(windowProvider), exclusion, PostToUiThread)
    {
    }

    /// <summary>Test seam: supplies the native handle descriptor directly and how UI work is scheduled.</summary>
    internal DesktopContentProtectionService(Func<(string Descriptor, nint Handle)?> handleProvider, IWindowCaptureExclusion exclusion, Action<Action> runOnUiThread)
    {
        ArgumentNullException.ThrowIfNull(handleProvider);
        ArgumentNullException.ThrowIfNull(exclusion);
        ArgumentNullException.ThrowIfNull(runOnUiThread);
        _handleProvider = handleProvider;
        _exclusion = exclusion;
        _runOnUiThread = runOnUiThread;
    }

    /// <inheritdoc />
    public ContentProtectionLevel Level => _exclusion.Level;

    /// <summary>Picks the exclusion for the current OS (a no-op level on Linux).</summary>
    public static IContentProtectionService CreateForCurrentOs(Func<Window?> windowProvider)
    {
        IWindowCaptureExclusion exclusion = OperatingSystem.IsWindows()
            ? new WindowsCaptureExclusion()
            : OperatingSystem.IsMacOS() ? new MacCaptureExclusion() : new UnsupportedCaptureExclusion();
        return new DesktopContentProtectionService(windowProvider, exclusion);
    }

    /// <inheritdoc />
    public void SetProtected(bool isProtected, string coverText)
    {
        lock (_gate)
        {
            _desired = isProtected;
        }

        _runOnUiThread(this.ApplyDesired);
    }

    /// <summary>Re-applies the remembered state; call once the main window exists so a late window is protected on first use.</summary>
    public void Reapply() => _runOnUiThread(this.ApplyDesired);

    /// <summary>Applies (or lifts) capture exclusion on another native window, such as the photo viewer window.</summary>
    public void ApplyToWindow(Window window, bool isProtected)
    {
        ArgumentNullException.ThrowIfNull(window);
        _runOnUiThread(() =>
        {
            (string Descriptor, nint Handle)? handle = DescribeHandle(() => window);
            if (handle is { } value && value.Handle != 0 && IsSupportedDescriptor(value.Descriptor))
            {
                _ = _exclusion.TrySet(value.Handle, isProtected);
            }
        });
    }

    private static bool IsSupportedDescriptor(string descriptor)
        => string.Equals(descriptor, WindowsDescriptor, StringComparison.Ordinal)
           || string.Equals(descriptor, MacDescriptor, StringComparison.Ordinal);

    private void ApplyDesired()
    {
        bool desired;
        lock (_gate)
        {
            desired = _desired;
        }

        (string Descriptor, nint Handle)? handle = _handleProvider();
        if (handle is not { } value || value.Handle == 0)
        {
            return;
        }

        if (!string.Equals(value.Descriptor, WindowsDescriptor, StringComparison.Ordinal)
            && !string.Equals(value.Descriptor, MacDescriptor, StringComparison.Ordinal))
        {
            return;
        }

        _ = _exclusion.TrySet(value.Handle, desired);
    }

    private static (string Descriptor, nint Handle)? DescribeHandle(Func<Window?> windowProvider)
    {
        Window? window = windowProvider();
        Avalonia.Platform.IPlatformHandle? handle = window?.TryGetPlatformHandle();
        return handle is null || handle.HandleDescriptor is null ? null : (handle.HandleDescriptor, handle.Handle);
    }

    private static void PostToUiThread(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
            return;
        }

        Dispatcher.UIThread.Post(action);
    }

    private sealed class UnsupportedCaptureExclusion : IWindowCaptureExclusion
    {
        public ContentProtectionLevel Level => ContentProtectionLevel.Unsupported;

        public bool TrySet(nint nativeHandle, bool exclude) => false;
    }
}
