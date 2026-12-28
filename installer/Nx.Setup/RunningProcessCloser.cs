// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Setup;

/// <summary>Gracefully stops application processes running from an install directory and retries transient file locks.</summary>
internal static class RunningProcessCloser
{
    internal static async Task StopProcessesInDirectoryAsync(string installDir, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(installDir) || !Directory.Exists(installDir))
        {
            return;
        }

        string fullInstallDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDir)) + Path.DirectorySeparatorChar;
        int selfPid = Environment.ProcessId;

        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.Id == selfPid)
                {
                    continue;
                }

                string? modulePath = TryGetMainModulePath(process);
                if (string.IsNullOrEmpty(modulePath))
                {
                    continue;
                }

                string fullModulePath = Path.GetFullPath(modulePath);
                if (!fullModulePath.StartsWith(fullInstallDir, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                await StopSingleProcessAsync(process, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    internal static void RetryIo(Action action, int maxAttempts = 5)
    {
        int delayMs = 80;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts && (ex is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(delayMs);
                delayMs *= 2;
            }
        }
    }

    private static async Task StopSingleProcessAsync(Process process, CancellationToken cancellationToken)
    {
        try
        {
            if (process.HasExited)
            {
                return;
            }

            _ = process.CloseMainWindow();
            using CancellationTokenSource gracefulCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            gracefulCts.CancelAfter(TimeSpan.FromMilliseconds(2500));
            try
            {
                await process.WaitForExitAsync(gracefulCts.Token).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
            }

            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                using CancellationTokenSource killCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                killCts.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    await process.WaitForExitAsync(killCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                }
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (Win32Exception)
        {
        }
    }

    private static string? TryGetMainModulePath(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch (Win32Exception)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }
}
