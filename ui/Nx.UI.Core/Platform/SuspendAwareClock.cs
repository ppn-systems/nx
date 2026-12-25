// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.InteropServices;

namespace Nx.UI.Core.Platform;

/// <summary>
/// The time since the device started, its sleep included, which no change of the date moves. The clock of .NET stops
/// while Linux, Android and Apple devices sleep.
/// </summary>
public static partial class SuspendAwareClock
{
    private const int LinuxBootTime = 7; // CLOCK_BOOTTIME
    private const int AppleMonotonic = 6; // CLOCK_MONOTONIC, which counts sleep there

    /// <summary>The time since the start of the device; 0 where it cannot be read.</summary>
    public static TimeSpan SinceBoot()
    {
        // Windows counts sleep in its tick count.
        if (OperatingSystem.IsWindows())
        {
            return TimeSpan.FromMilliseconds(Environment.TickCount64);
        }

        TimeSpec now = default;
        int result = OperatingSystem.IsAndroid() ? ReadAndroid(LinuxBootTime, ref now)
            : OperatingSystem.IsLinux() ? ReadLinux(LinuxBootTime, ref now)
            : OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst() ? ReadApple(AppleMonotonic, ref now)
            : -1;
        return result == 0 ? TimeSpan.FromSeconds(now.Seconds) + TimeSpan.FromTicks(now.Nanoseconds / 100) : TimeSpan.Zero;
    }

    [LibraryImport("libc.so.6", EntryPoint = "clock_gettime")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int ReadLinux(int clock, ref TimeSpec time);

    [LibraryImport("libc.so", EntryPoint = "clock_gettime")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int ReadAndroid(int clock, ref TimeSpec time);

    [LibraryImport("/usr/lib/libSystem.dylib", EntryPoint = "clock_gettime")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int ReadApple(int clock, ref TimeSpec time);

    // Both fields have the width of a pointer on every platform of the app.
    [StructLayout(LayoutKind.Sequential)]
    private struct TimeSpec
    {
        public nint Seconds;
        public nint Nanoseconds;
    }
}
