// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Shell.Platform.ContentProtection.Abstractions.Abstractions;
using Nx.UI.Core.Platform;

namespace Nx.Shell.Platform.ContentProtection;

/// <summary>
/// Windows: <c>SetWindowDisplayAffinity(hwnd, 0x11)</c> hides the window from screenshots and recordings (still visible on the
/// physical monitor). Needs Windows 10 build 19041; older builds report <see cref="ContentProtectionLevel.Unsupported"/>
/// because the only alternative would black the window out for the user too.
/// </summary>
internal sealed class WindowsCaptureExclusion : IWindowCaptureExclusion
{
    private const uint ExcludeFromCapture = 0x11;
    private const uint None = 0x0;

    /// <inheritdoc />
    public ContentProtectionLevel Level
        => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) ? ContentProtectionLevel.Enforced : ContentProtectionLevel.Unsupported;

    /// <inheritdoc />
    public bool TrySet(nint nativeHandle, bool exclude)
    {
        if (nativeHandle == 0 || this.Level != ContentProtectionLevel.Enforced)
        {
            return false;
        }

        try
        {
            return WindowsDisplayAffinityNative.SetWindowDisplayAffinity(nativeHandle, exclude ? ExcludeFromCapture : None);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or System.Runtime.InteropServices.MarshalDirectiveException)
        {
            return false;
        }
    }
}
