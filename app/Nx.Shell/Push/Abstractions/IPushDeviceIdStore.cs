// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Shell.Push.Abstractions;

/// <summary>Persists the server-issued push device id per scope (server + organization + member).</summary>
public interface IPushDeviceIdStore
{
    /// <summary>Loads the stored device id for <paramref name="scopeKey"/>, or <see langword="null"/>.</summary>
    Task<Guid?> LoadAsync(string scopeKey, CancellationToken ct = default);

    /// <summary>Stores (or, with <see langword="null"/>, clears) the device id for <paramref name="scopeKey"/>.</summary>
    Task SaveAsync(string scopeKey, Guid? deviceId, CancellationToken ct = default);
}
