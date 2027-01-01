// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Shell.Platform.ContentProtection.Abstractions.Abstractions;
using Nx.UI.Core.Platform;

namespace Nx.Shell.Platform.ContentProtection;

/// <summary>
/// macOS: <c>NSWindow.sharingType = NSWindowSharingNone</c> is the only public switch. Since macOS 15 ScreenCaptureKit
/// (the system screenshot and recording tools) ignores it, so the level is <see cref="ContentProtectionLevel.Partial"/>.
/// </summary>
internal sealed class MacCaptureExclusion : IWindowCaptureExclusion
{
    private const nuint SharingNone = 0;
    private const nuint SharingReadOnly = 1;

    /// <inheritdoc />
    public ContentProtectionLevel Level => OperatingSystem.IsMacOS() ? ContentProtectionLevel.Partial : ContentProtectionLevel.Unsupported;

    /// <inheritdoc />
    public bool TrySet(nint nativeHandle, bool exclude)
    {
        if (nativeHandle == 0 || !OperatingSystem.IsMacOS())
        {
            return false;
        }

        try
        {
            nint selector = ObjCRuntimeNative.sel_registerName("setSharingType:");
            ObjCRuntimeNative.MsgSendVoidNuint(nativeHandle, selector, exclude ? SharingNone : SharingReadOnly);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }
}
