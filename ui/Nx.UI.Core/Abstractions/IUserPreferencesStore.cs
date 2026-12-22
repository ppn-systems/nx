// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Persists <see cref="UserPreferences"/> across sessions without reflection.
/// </summary>
public interface IUserPreferencesStore
{
    /// <summary>Loads saved <see cref="UserPreferences"/> or returns defaults.</summary>
    Task<UserPreferences> LoadAsync(CancellationToken ct = default);

    /// <summary>Saves <paramref name="preferences"/> durably.</summary>
    Task SaveAsync(UserPreferences preferences, CancellationToken ct = default);
}
