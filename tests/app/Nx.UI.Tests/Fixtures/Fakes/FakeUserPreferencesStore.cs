// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.Tests.Fixtures.Fakes;

/// <summary>
/// In-memory <see cref="IUserPreferencesStore"/> for tests and headless sessions.
/// </summary>
public sealed class FakeUserPreferencesStore : IUserPreferencesStore
{
    private UserPreferences _current = new();

    /// <summary>How many writes were asked for.</summary>
    public int Saves { get; private set; }

    /// <inheritdoc />
    public Task<UserPreferences> LoadAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(_current);
    }

    /// <inheritdoc />
    public Task SaveAsync(UserPreferences preferences, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        _ = ct;
        _current = preferences;
        this.Saves++;
        return Task.CompletedTask;
    }
}
