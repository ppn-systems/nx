// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Nx.Install.Infrastructure.Windows;

/// <summary>Native AOT-safe Windows elevation and reboot-delete helpers.</summary>
internal static partial class WindowsElevationService
{
    private const uint TokenQuery = 0x0008;
    private const int TokenElevationClass = 20;
    private const int ErrorCancelled = 1223;
    private const uint MoveFileDelayUntilReboot = 0x00000004;

    /// <summary>Returns <see langword="true"/> when the current process already holds an elevated Administrator token.</summary>
    internal static unsafe bool IsProcessElevated()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        if (OpenProcessToken(GetCurrentProcess(), TokenQuery, out nint tokenHandle) == 0 || tokenHandle == 0)
        {
            return false;
        }

        try
        {
            TOKEN_ELEVATION elevation;
            int ok = GetTokenInformation(
                tokenHandle,
                TokenElevationClass,
                &elevation,
                (uint)sizeof(TOKEN_ELEVATION),
                out uint _);
            return ok != 0 && elevation.TokenIsElevated != 0;
        }
        finally
        {
            _ = CloseHandle(tokenHandle);
        }
    }

    /// <summary>
    /// Starts <paramref name="exePath"/> elevated through Windows' prompt. Returns <see langword="null"/> when the prompt
    /// is refused.
    /// </summary>
    internal static Process? StartElevated(string exePath, string arguments)
    {
        try
        {
            return Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = arguments,
                WorkingDirectory = Environment.SystemDirectory,
                UseShellExecute = true,
                Verb = "runas",
            });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return null;
        }
    }

    /// <summary>Schedules deletion of a locked file or directory on next Windows reboot.</summary>
    internal static void ScheduleDeleteOnReboot(string filePath)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        _ = MoveFileExW(filePath, null, MoveFileDelayUntilReboot);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_ELEVATION
    {
        public uint TokenIsElevated;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("advapi32.dll", SetLastError = true)]
    private static partial int OpenProcessToken(nint processHandle, uint desiredAccess, out nint tokenHandle);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    private static unsafe partial int GetTokenInformation(
        nint tokenHandle,
        int tokenInformationClass,
        void* tokenInformation,
        uint tokenInformationLength,
        out uint returnLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int CloseHandle(nint handle);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial int MoveFileExW(
        string lpExistingFileName,
        string? lpNewFileName,
        uint dwFlags);
}
