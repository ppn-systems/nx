// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;

namespace Nx.UI.Core.Preferences;

/// <summary>
/// In-memory <see cref="IStartupRegistrationService"/> for headless UI and unit tests.
/// </summary>
public sealed class InMemoryStartupRegistrationService : IStartupRegistrationService
{
    /// <summary>True when startup launch is currently registered.</summary>
    public bool IsRegistered { get; private set; }

    /// <summary>Number of calls to <see cref="SetRegisteredAsync"/>.</summary>
    public int SetCallCount { get; private set; }

    /// <inheritdoc />
    public Task<bool> IsRegisteredAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(this.IsRegistered);
    }

    /// <inheritdoc />
    public Task SetRegisteredAsync(bool enabled, CancellationToken ct = default)
    {
        _ = ct;
        this.IsRegistered = enabled;
        this.SetCallCount++;
        return Task.CompletedTask;
    }
}
