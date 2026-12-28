// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Nx.Install;

/// <summary>Uses the official Windows Restart Manager API to close locked binaries and retries transient IO locks.</summary>
internal static partial class RunningProcessCloser
{
    private const int RmForceShutdown = 0x1;
    private const int ErrorMoreData = 234;
    private const int BatchSize = 64;

    internal static void StopProcessesInDirectory(string installDir)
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
