// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Nx.Shell.Platform.Desktop;

/// <summary>
/// Windows lets only the process the member just started take the foreground. A second start hands that right to the
/// running app before it asks it to show itself; without it the taskbar button only flashes.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class ForegroundHandOver
{
    /// <summary>Best effort: a call that fails changes nothing.</summary>
    /// <param name="pipe">The connected client end of the pipe to the running app.</param>
    public static void ToServerOf(SafePipeHandle pipe)
    {
        if (GetNamedPipeServerProcessId(pipe, out uint processId))
        {
            _ = AllowSetForegroundWindow(processId);
        }
    }

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);
}
