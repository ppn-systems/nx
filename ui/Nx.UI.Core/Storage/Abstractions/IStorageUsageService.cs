// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Storage.Abstractions;

/// <summary>
/// Measures and clears local client cache for the Storage Management settings screen.
/// </summary>
public interface IStorageUsageService
{
    /// <summary>Measures current local storage usage.</summary>
    Task<LocalStorageUsageSnapshot> MeasureAsync(CancellationToken ct = default);

    /// <summary>Clears the downloaded media of every account and returns the refreshed usage snapshot.</summary>
    Task<LocalStorageUsageSnapshot> ClearCacheAsync(CancellationToken ct = default);
}
