// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Preferences;

/// <summary>
/// In-memory <see cref="IUserPreferencesStore"/> for tests and headless sessions.
/// </summary>
public sealed class InMemoryUserPreferencesStore : IUserPreferencesStore
{
    private UserPreferences _current = new();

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
        return Task.CompletedTask;
    }
}
