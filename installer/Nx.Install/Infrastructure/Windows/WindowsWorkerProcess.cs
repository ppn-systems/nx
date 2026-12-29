// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics;
using System.Threading.Tasks;
using Nx.Install.Abstractions;

namespace Nx.Install.Infrastructure.Windows;

/// <summary>The elevated process, followed through its handle.</summary>
internal sealed class WindowsWorkerProcess(Process process) : IWorkerProcess
{
    public async Task<int> WaitForExitAsync()
    {
        await process.WaitForExitAsync().ConfigureAwait(false);
        return process.ExitCode;
    }

    public void Dispose() => process.Dispose();
}
