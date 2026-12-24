// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Socket.Sessions.Abstractions;

/// <summary>Persistent store of device-session tokens and the stable per-installation device id.</summary>
public interface ISessionTokenVault
{
    /// <summary>Reads the entry stored for <paramref name="key"/>, or <see langword="null"/>.</summary>
    ValueTask<SessionVaultEntry?> ReadAsync(SessionVaultKey key, CancellationToken ct = default);

    /// <summary>Reads every entry, the highest <see cref="SessionVaultEntry.LastUsedAtUnixMs"/> first.</summary>
    ValueTask<IReadOnlyList<SessionVaultEntry>> ReadAllAsync(CancellationToken ct = default);

    /// <summary>
    /// Reads the entry of <paramref name="organizationId"/> with the highest <see cref="SessionVaultEntry.LastUsedAtUnixMs"/>,
    /// or <see langword="null"/>.
    /// </summary>
    ValueTask<SessionVaultEntry?> ReadMostRecentOfOrganizationAsync(Guid organizationId, CancellationToken ct = default);

    /// <summary>Inserts or replaces the entry stored under <see cref="SessionVaultEntry.Key"/>.</summary>
    ValueTask WriteAsync(SessionVaultEntry entry, CancellationToken ct = default);

    /// <summary>Deletes the entry for <paramref name="key"/>; a no-op when absent.</summary>
    ValueTask DeleteAsync(SessionVaultKey key, CancellationToken ct = default);

    /// <summary>
    /// Deletes the entry for <paramref name="key"/> only when it belongs to <paramref name="deviceSessionId"/> (ignored when
    /// empty) or its token is one of <paramref name="tokens"/>, so that one session never removes what another stored. Reading, comparing and deleting are one step against <see cref="WriteAsync"/>,
    /// and a persistent store keeps no earlier copy of a deleted token.
    /// </summary>
    ValueTask DeleteSessionAsync(SessionVaultKey key, Guid deviceSessionId, IReadOnlyCollection<string> tokens, CancellationToken ct = default);

    /// <summary>Returns the device id of this installation, creating it once.</summary>
    ValueTask<Guid> GetOrCreateDeviceIdAsync(CancellationToken ct = default);
}
