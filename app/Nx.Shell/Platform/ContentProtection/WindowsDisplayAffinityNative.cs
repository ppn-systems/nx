// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Runtime.InteropServices;

namespace Nx.Shell.Platform.ContentProtection;

/// <summary>Source-generated user32 binding for window display affinity.</summary>
internal static partial class WindowsDisplayAffinityNative
{
    [LibraryImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
}
