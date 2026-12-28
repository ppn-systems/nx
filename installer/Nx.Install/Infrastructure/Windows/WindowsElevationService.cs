// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Nx.Install.Domain;

namespace Nx.Install.Infrastructure.Windows;

/// <summary>Native AOT-safe Windows UAC elevation detection, directory permission probing, relaunch, and reboot-delete helper.</summary>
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
            return true;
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

    /// <summary>Returns <see langword="true"/> when writing to <paramref name="installDir"/> requires Administrator elevation.</summary>
    internal static bool RequiresElevation(string installDir)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(installDir) || IsProcessElevated())
        {
            return false;
        }

        if (InstallLayoutPolicy.IsUnderProgramFiles(installDir))
        {
            return true;
        }

        string fullTarget;
        try
        {
            fullTarget = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDir.Trim()));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrWhiteSpace(windowsDir))
        {
            string normalizedWin = Path.TrimEndingDirectorySeparator(Path.GetFullPath(windowsDir));
            if (string.Equals(fullTarget, normalizedWin, StringComparison.OrdinalIgnoreCase)
                || fullTarget.StartsWith(normalizedWin + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        string? probeDir = fullTarget;
        while (!string.IsNullOrEmpty(probeDir) && !Directory.Exists(probeDir))
        {
            probeDir = Path.GetDirectoryName(probeDir);
        }

        if (string.IsNullOrEmpty(probeDir))
        {
            return false;
        }

        string probeFile = Path.Combine(probeDir, $".nx-write-probe-{Guid.NewGuid():N}.tmp");
        try
        {
            using FileStream stream = new(probeFile, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        finally
        {
            try
            {
                if (File.Exists(probeFile))
                {
                    File.Delete(probeFile);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Launches a new elevated instance of the current installer executable via Windows UAC (<c>runas</c>).</summary>
    internal static bool TryStartElevated(string arguments, out bool cancelledByUser)
    {
        cancelledByUser = false;
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return false;
        }

        try
        {
            using Process? started = Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = arguments,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty,
                UseShellExecute = true,
                Verb = "runas",
            });
            return started is not null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            cancelledByUser = true;
            return false;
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

    /// <summary>Quotes a command-line argument safely for Windows CreateProcess parsing.</summary>
    internal static string QuoteArgument(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "\"\"";
        }

        string escaped = value.Replace("\"", "\\\"", StringComparison.Ordinal);
        if (escaped.EndsWith('\\'))
        {
            escaped += "\\";
        }

        return $"\"{escaped}\"";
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
