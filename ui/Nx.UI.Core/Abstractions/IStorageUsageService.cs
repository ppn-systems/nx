// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Measures and clears local client cache for the Storage Management settings screen.
/// </summary>
public interface IStorageUsageService
{
    /// <summary>Measures current local storage usage.</summary>
    Task<StorageUsageSnapshot> MeasureAsync(int otherAccountCount, CancellationToken ct = default);

    /// <summary>Clears temporary cache files and returns the refreshed usage snapshot.</summary>
    Task<StorageUsageSnapshot> ClearCacheAsync(int otherAccountCount, CancellationToken ct = default);
}
