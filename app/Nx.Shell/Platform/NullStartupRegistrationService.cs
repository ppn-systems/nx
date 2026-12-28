// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;

namespace Nx.Shell.Platform;

/// <summary>Never starts the app with the system.</summary>
internal sealed class NullStartupRegistrationService : IStartupRegistrationService
{
    /// <inheritdoc />
    public bool IsOnByDefault => false;

    /// <inheritdoc />
    public Task<bool> IsRegisteredAsync(CancellationToken ct = default) => Task.FromResult(false);

    /// <inheritdoc />
    public Task SetRegisteredAsync(bool enabled, CancellationToken ct = default) => Task.CompletedTask;
}
