// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;

namespace Nx.Install.Abstractions;

/// <summary>The elevated process the window started.</summary>
public interface IWorkerProcess : IDisposable
{
    /// <summary>Completes with the exit code.</summary>
    Task<int> WaitForExitAsync();
}
