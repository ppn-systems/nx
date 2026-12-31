// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.UI.Tests.Fixtures.Fakes;

/// <summary>
/// In-memory <see cref="IStartupRegistrationService"/> for headless UI and unit tests.
/// </summary>
public sealed class FakeStartupRegistrationService : IStartupRegistrationService
{
    /// <summary>True when startup launch is currently registered.</summary>
    public bool IsRegistered { get; private set; }

    /// <inheritdoc />
    public bool IsOnByDefault { get; init; }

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
        return Task.CompletedTask;
    }
}
