// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Install.Application;

/// <summary>
/// What the exit code of a quiet removal by <c>msiexec</c> means. Windows Installer runs one installation at a time on a
/// computer and refuses the others meanwhile, so that code alone is waited for.
/// </summary>
internal static class MsiRemoval
{
    private const int Removed = 0;

    // Another installation is already in progress.
    private const int Busy = 1618;

    // Removed, and a file in use goes at the next restart.
    private const int RestartRequired = 3010;

    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan s_pause = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Runs <paramref name="msiexec"/>, again after a <paramref name="wait"/> while Windows Installer is busy and the
    /// limit is not reached, and throws unless the last run removed the product.
    /// </summary>
    public static void Run(Func<int> msiexec, TimeProvider time, Action<TimeSpan> wait)
    {
        long started = time.GetTimestamp();
        int code = msiexec();
        while (code == Busy && time.GetElapsedTime(started) < s_limit)
        {
            wait(s_pause);
            code = msiexec();
        }

        if (code is not (Removed or RestartRequired))
        {
            throw new InvalidOperationException($"Removing the earlier installation failed with code {code}.");
        }
    }
}
