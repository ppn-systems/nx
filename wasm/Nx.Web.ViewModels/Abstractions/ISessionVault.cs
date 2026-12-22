// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Abstractions;

/// <summary>
/// Browser storage for the session vault entry and the per-browser device identifier.
/// </summary>
public interface ISessionVault
{
    /// <summary>Reads the vault entry, preferring <c>localStorage</c> then <c>sessionStorage</c>; null when absent.</summary>
    ValueTask<VaultEntry?> ReadAsync();

    /// <summary>
    /// Writes the entry to <c>localStorage</c> (persistent) or <c>sessionStorage</c> and removes it from the other.
    /// Returns true only when the entry is stored and reads back; false when storage refused it (never throws for a storage failure).
    /// </summary>
    ValueTask<bool> WriteAsync(VaultEntry entry);

    /// <summary>Removes the entry from both storages.</summary>
    ValueTask ClearAsync();

    /// <summary>Returns the device id of this browser profile, creating it once.</summary>
    ValueTask<Guid> GetOrCreateDeviceIdAsync();

    /// <summary>Subscribes to <c>storage</c> events: the callback receives true when the entry was removed by another tab.</summary>
    IDisposable SubscribeChanges(Action<bool> entryRemoved);
}
