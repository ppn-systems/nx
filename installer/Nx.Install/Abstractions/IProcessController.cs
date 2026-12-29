// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;

namespace Nx.Install.Abstractions;

/// <summary>Stops and starts the app around a change of its files.</summary>
public interface IProcessController
{
    /// <summary>Waits briefly for the process to exit.</summary>
    Task WaitForExitAsync(int pid, CancellationToken cancellationToken);

    /// <summary>Stops processes that run or loaded a binary inside <paramref name="directory"/>, except the installer itself.</summary>
    void StopProcessesInDirectory(string directory, string installerFileName);

    /// <summary>
    /// Starts the app as the signed-in user, never elevated. With <paramref name="verify"/>, returns
    /// <see langword="false"/> when it ends with an error at once.
    /// </summary>
    Task<bool> LaunchAsync(string executablePath, bool verify, CancellationToken cancellationToken);

    /// <summary>Whether a process of the file at <paramref name="executablePath"/> runs.</summary>
    bool IsRunning(string executablePath);
}
