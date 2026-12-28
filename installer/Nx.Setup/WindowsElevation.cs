// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Nx.Setup;

/// <summary>Native AOT-safe Windows UAC elevation detection, directory permission probing, and relaunch helpers.</summary>
internal static partial class WindowsElevation
{
    private const uint TokenQuery = 0x0008;
    private const int TokenElevationClass = 20;
    private const int ErrorCancelled = 1223;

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

        if (InstallLayout.IsUnderProgramFiles(installDir))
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

    /// <summary>Launches a new elevated instance of the current setup executable via Windows UAC (<c>runas</c>).</summary>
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

    /// <summary>Serializes a wizard <see cref="SetupInstallPlan"/> into command-line arguments for an elevated relaunch.</summary>
    internal static string BuildResumePlanArguments(SetupInstallPlan plan, SetupLanguage language)
    {
        ArgumentNullException.ThrowIfNull(plan);
        string lang = language == SetupLanguage.Vietnamese ? "vi" : "en";
        return string.Join(
            ' ',
            "--resume-plan",
            "--install-dir",
            QuoteArgument(plan.InstallDir),
            "--version",
            QuoteArgument(plan.SelectedRelease.Version),
            "--lang",
            lang,
            "--machine-scope",
            plan.MachineScope ? "1" : "0",
            "--desktop-shortcut",
            plan.CreateDesktopShortcut ? "1" : "0",
            "--start-menu-shortcut",
            plan.CreateStartMenuShortcut ? "1" : "0",
            "--startup",
            plan.RegisterWindowsStartup ? "1" : "0");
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
}
