// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;

namespace Nx.Install.Abstractions;

/// <summary>Controls running application processes during installation, staged updates, and uninstalls.</summary>
public interface IProcessController
{
    /// <summary>Waits briefly for the specified process ID to exit.</summary>
    Task WaitForExitAsync(int pid, CancellationToken cancellationToken);

    /// <summary>Stops any processes running executables or DLLs inside <paramref name="installDir"/>.</summary>
    void StopProcessesInDirectory(string installDir);

    /// <summary>Launches <paramref name="executablePath"/> and optionally verifies it survives the healthy startup window.</summary>
    Task LaunchAndVerifyAsync(string executablePath, bool verifyHealthyStartup, CancellationToken cancellationToken);
}
