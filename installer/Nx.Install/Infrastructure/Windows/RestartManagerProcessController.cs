// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Abstractions;

namespace Nx.Install.Infrastructure.Windows;

/// <summary>Windows Restart Manager implementation of <see cref="IProcessController"/>.</summary>
public sealed partial class RestartManagerProcessController : IProcessController
{
    private const int RmForceShutdown = 0x1;
    private const int ErrorMoreData = 234;
    private const int BatchSize = 64;
    private readonly int _healthyStartupWindowMs;

    /// <summary>Initializes a new <see cref="RestartManagerProcessController"/>.</summary>
    public RestartManagerProcessController(int healthyStartupWindowMs = 4000)
        => _healthyStartupWindowMs = healthyStartupWindowMs;

    /// <inheritdoc />
    public async Task WaitForExitAsync(int pid, CancellationToken cancellationToken)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (ArgumentException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    /// <inheritdoc />
    public void StopProcessesInDirectory(string directory, string installerFileName)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return;
        }

        List<string> binaries = [];

        foreach (string file in Directory.EnumerateFiles(directory, "*.*", SearchOption.AllDirectories))
        {
            if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                && !file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // The installer's own windows and workers run from these folders too.
            if (!string.Equals(Path.GetFileName(file), installerFileName, StringComparison.OrdinalIgnoreCase))
            {
                binaries.Add(Path.GetFullPath(file));
            }
        }

        if (binaries.Count == 0)
        {
            return;
        }

        string sessionKey = Guid.NewGuid().ToString("N");
        if (RmStartSession(out uint sessionHandle, 0, sessionKey) != 0)
        {
            return;
        }

        try
        {
            for (int offset = 0; offset < binaries.Count; offset += BatchSize)
            {
                int count = Math.Min(BatchSize, binaries.Count - offset);
                string[] batch = [.. binaries.GetRange(offset, count)];
                _ = RmRegisterResources(sessionHandle, (uint)batch.Length, batch, 0, null, 0, null);
            }

            uint procInfoCount = 0;
            int listResult = RmGetList(sessionHandle, out uint procInfoNeeded, ref procInfoCount, null, out uint _);
            if ((listResult == ErrorMoreData || listResult == 0) && procInfoNeeded > 0)
            {
                _ = RmShutdown(sessionHandle, RmForceShutdown, 0);
            }
        }
        finally
        {
            _ = RmEndSession(sessionHandle);
        }
    }

    /// <inheritdoc />
    public async Task<bool> LaunchAsync(string executablePath, bool verify, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(executablePath);
        bool throughShell = WindowsElevationService.IsProcessElevated() && OperatingSystem.IsWindows();
        ProcessStartInfo start = BuildLaunch(executablePath, throughShell, Environment.GetFolderPath(Environment.SpecialFolder.Windows));

        using Process? launched = Process.Start(start);
        if (!verify || throughShell || launched is null)
        {
            return true;
        }

        await Task.Delay(_healthyStartupWindowMs, cancellationToken).ConfigureAwait(false);
        return !launched.HasExited || launched.ExitCode == 0;
    }

    /// <inheritdoc />
    public bool IsRunning(string executablePath)
    {
        foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executablePath)))
        {
            using (process)
            {
                try
                {
                    if (string.Equals(process.MainModule?.FileName, executablePath, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    // Ended meanwhile, or not to be looked into.
                }
            }
        }

        return false;
    }

    // An elevated process hands the path to the shell's own, so that nothing is started or opened as administrator.
    // A document is opened by its handler; a program is started directly. The shell's launcher must not stand in the
    // target's folder: a current directory keeps a folder from being removed, and an uninstall may follow at once.
    internal static ProcessStartInfo BuildLaunch(string path, bool elevated, string windowsDirectory)
    {
        ProcessStartInfo start = new()
        {
            FileName = elevated ? Path.Combine(windowsDirectory, "explorer.exe") : path,
            WorkingDirectory = elevated ? windowsDirectory : Path.GetDirectoryName(path) ?? string.Empty,
            UseShellExecute = !elevated && !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase),
        };
        if (elevated)
        {
            start.ArgumentList.Add(path);
        }

        return start;
    }

    [LibraryImport("rstrtmgr.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int RmStartSession(out uint pSessionHandle, int dwSessionFlags, string strSessionKey);

    [LibraryImport("rstrtmgr.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int RmRegisterResources(
        uint dwSessionHandle,
        uint nFiles,
        string[] rgsFilenames,
        uint nApplications,
        nint[]? rgApplications,
        uint nServices,
        string[]? rgsServiceNames);

    [LibraryImport("rstrtmgr.dll")]
    private static partial int RmGetList(
        uint dwSessionHandle,
        out uint pnProcInfoNeeded,
        ref uint pnProcInfo,
        nint[]? rgAffectedApps,
        out uint lpdwRebootReasons);

    [LibraryImport("rstrtmgr.dll")]
    private static partial int RmShutdown(uint dwSessionHandle, uint lActionFlags, nint fnStatus);

    [LibraryImport("rstrtmgr.dll")]
    private static partial int RmEndSession(uint dwSessionHandle);
}
