// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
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
    public void StopProcessesInDirectory(string installDir)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(installDir) || !Directory.Exists(installDir))
        {
            return;
        }

        string? selfPath = Environment.ProcessPath is { Length: > 0 } p ? Path.GetFullPath(p) : null;
        List<string> binaries = [];

        foreach (string file in Directory.EnumerateFiles(installDir, "*.*", SearchOption.AllDirectories))
        {
            if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                && !file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string full = Path.GetFullPath(file);
            if (selfPath is not null && string.Equals(full, selfPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            binaries.Add(full);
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
    public async Task LaunchAndVerifyAsync(string executablePath, bool verifyHealthyStartup, CancellationToken cancellationToken)
    {
        (Process? launched, bool delegatedToShell) = LaunchProcess(executablePath);
        using (launched)
        {
            if (!delegatedToShell && verifyHealthyStartup && launched is not null)
            {
                await Task.Delay(_healthyStartupWindowMs, cancellationToken).ConfigureAwait(false);
                if (launched.HasExited && launched.ExitCode != 0)
                {
                    throw new InvalidOperationException($"Updated application exited immediately with code {launched.ExitCode}.");
                }
            }
        }
    }

    private static (Process? Process, bool DelegatedToShell) LaunchProcess(string exePath)
    {
        if (OperatingSystem.IsWindows() && WindowsElevationService.IsProcessElevated())
        {
            string explorerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            if (File.Exists(explorerPath))
            {
                Process? shellProcess = Process.Start(new ProcessStartInfo
                {
                    FileName = explorerPath,
                    Arguments = WindowsElevationService.QuoteArgument(exePath),
                    UseShellExecute = false,
                });
                shellProcess?.Dispose();
                return (null, true);
            }
        }

        Process? started = Process.Start(new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty,
            UseShellExecute = true,
        });
        return (started, false);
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
