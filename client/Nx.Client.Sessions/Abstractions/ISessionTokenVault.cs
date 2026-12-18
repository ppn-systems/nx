// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Client.Sessions.Abstractions;

/// <summary>Persistent store of device-session tokens and the stable per-installation device id.</summary>
public interface ISessionTokenVault
{
    /// <summary>Reads the entry stored for <paramref name="key"/>, or <see langword="null"/>.</summary>
    ValueTask<SessionVaultEntry?> ReadAsync(SessionVaultKey key, CancellationToken ct = default);

    /// <summary>Reads the entry with the highest <see cref="SessionVaultEntry.LastUsedAtUnixMs"/>, or <see langword="null"/>.</summary>
    ValueTask<SessionVaultEntry?> ReadMostRecentAsync(CancellationToken ct = default);

    /// <summary>Inserts or replaces the entry stored under <see cref="SessionVaultEntry.Key"/>.</summary>
    ValueTask WriteAsync(SessionVaultEntry entry, CancellationToken ct = default);

    /// <summary>Deletes the entry for <paramref name="key"/>; a no-op when absent.</summary>
    ValueTask DeleteAsync(SessionVaultKey key, CancellationToken ct = default);

    /// <summary>Returns the device id of this installation, creating it once.</summary>
    ValueTask<Guid> GetOrCreateDeviceIdAsync(CancellationToken ct = default);
}
