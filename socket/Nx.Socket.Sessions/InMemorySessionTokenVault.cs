// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Sessions.Abstractions;

namespace Nx.Socket.Sessions;

/// <summary>Process-lifetime, thread-safe vault for tests and as the default when no vault is supplied.</summary>
public sealed class InMemorySessionTokenVault : ISessionTokenVault
{
    private readonly Lock _gate = new();
    private readonly Dictionary<SessionVaultKey, SessionVaultEntry> _entries = [];
    private Guid _deviceId;

    /// <inheritdoc />
    public ValueTask<SessionVaultEntry?> ReadAsync(SessionVaultKey key, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return ValueTask.FromResult(_entries.GetValueOrDefault(key));
        }
    }

    /// <inheritdoc />
    public ValueTask<SessionVaultEntry?> ReadMostRecentAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            SessionVaultEntry? best = null;
            foreach (SessionVaultEntry entry in _entries.Values)
            {
                if (best is null || entry.LastUsedAtUnixMs > best.LastUsedAtUnixMs)
                {
                    best = entry;
                }
            }

            return ValueTask.FromResult(best);
        }
    }

    /// <inheritdoc />
    public ValueTask<SessionVaultEntry?> ReadMostRecentOfOrganizationAsync(Guid organizationId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return ValueTask.FromResult(_entries.Values
                .Where(entry => entry.OrganizationId == organizationId)
                .MaxBy(static entry => entry.LastUsedAtUnixMs));
        }
    }

    /// <inheritdoc />
    public ValueTask WriteAsync(SessionVaultEntry entry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            _entries[entry.Key] = entry;
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask DeleteAsync(SessionVaultKey key, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _ = _entries.Remove(key);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask DeleteSessionAsync(SessionVaultKey key, Guid deviceSessionId, IReadOnlyCollection<string> tokens, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out SessionVaultEntry? entry)
                && ((deviceSessionId != Guid.Empty && entry.DeviceSessionId == deviceSessionId) || tokens.Contains(entry.Token, StringComparer.Ordinal)))
            {
                _ = _entries.Remove(key);
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<Guid> GetOrCreateDeviceIdAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_deviceId == Guid.Empty)
            {
                _deviceId = Guid.CreateVersion7();
            }

            return ValueTask.FromResult(_deviceId);
        }
    }
}
