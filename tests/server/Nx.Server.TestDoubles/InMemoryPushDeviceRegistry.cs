// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Push;
using Nx.Contracts.Identity.Push;
using Nx.Domain.Identifiers;
using Nx.Domain.Push;

namespace Nx.Server.TestDoubles;

/// <summary>In-memory <see cref="IPushDeviceRegistry"/> mirroring the PostgreSQL upsert, invalidate, and trim semantics.</summary>
public sealed class InMemoryPushDeviceRegistry : IPushDeviceRegistry
{
    private readonly Lock _gate = new();
    private readonly List<PushDeviceRecord> _rows = [];
    private readonly HashSet<Guid> _invalidated = [];
    private long _tick;

    /// <summary>Snapshot of every stored row (active and invalidated).</summary>
    public IReadOnlyList<PushDeviceRecord> Rows
    {
        get
        {
            lock (_gate)
            {
                return [.. _rows];
            }
        }
    }

    /// <summary>Whether the row is still delivered to.</summary>
    public bool IsActive(Guid deviceId)
    {
        lock (_gate)
        {
            return !_invalidated.Contains(deviceId);
        }
    }

    /// <summary>Snapshot of active rows for one member.</summary>
    public IReadOnlyList<PushDeviceRecord> Active(OrganizationId organizationId, MemberId memberId)
    {
        lock (_gate)
        {
            return [.. _rows.Where(r => r.OrganizationId == organizationId && r.MemberId == memberId && !_invalidated.Contains(r.Id))];
        }
    }

    /// <inheritdoc />
    public Task<PushDeviceRecord> UpsertDeviceAsync(PushDeviceRecord device, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.Provider == PushProvider.Wns && !WnsChannelUri.IsValid(device.Token))
        {
            throw new ArgumentException("WNS channel URI must be https on *.notify.windows.com.", nameof(device));
        }

        lock (_gate)
        {
            DateTimeOffset now = this.Now();
            int index = _rows.FindIndex(r => r.OrganizationId == device.OrganizationId && r.Provider == device.Provider && r.Token == device.Token);
            PushDeviceRecord saved;
            if (index >= 0)
            {
                saved = _rows[index] with
                {
                    MemberId = device.MemberId,
                    DeviceSessionId = device.DeviceSessionId,
                    Platform = device.Platform,
                    AppId = device.AppId,
                    Locale = device.Locale,
                    UpdatedAt = now,
                };
                _rows[index] = saved;
                _ = _invalidated.Remove(saved.Id);
            }
            else
            {
                saved = device with { CreatedAt = now, UpdatedAt = now };
                _rows.Add(saved);
            }

            return Task.FromResult(saved);
        }
    }

    /// <inheritdoc />
    public Task<int> InvalidateDevicesForSessionAsync(OrganizationId organizationId, Guid deviceSessionId, CancellationToken ct = default)
        => Task.FromResult(this.Invalidate(r => r.OrganizationId == organizationId && r.DeviceSessionId == deviceSessionId));

    /// <inheritdoc />
    public Task<int> InvalidateDevicesForSessionsAsync(OrganizationId organizationId, IReadOnlyCollection<DeviceSessionId> deviceSessionIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(deviceSessionIds);
        if (deviceSessionIds.Count == 0)
        {
            return Task.FromResult(0);
        }

        HashSet<Guid> ids = [.. deviceSessionIds.Select(static d => d.Value)];
        return Task.FromResult(this.Invalidate(r => r.OrganizationId == organizationId && r.DeviceSessionId is { } sessionId && ids.Contains(sessionId)));
    }

    /// <inheritdoc />
    public Task<int> InvalidateDevicesForMemberAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => Task.FromResult(this.Invalidate(r => r.OrganizationId == organizationId && r.MemberId == memberId));

    /// <inheritdoc />
    public Task<bool> InvalidateOwnedDeviceAsync(OrganizationId organizationId, MemberId memberId, Guid deviceId, CancellationToken ct = default)
        => Task.FromResult(this.Invalidate(r => r.OrganizationId == organizationId && r.MemberId == memberId && r.Id == deviceId) > 0);

    /// <inheritdoc />
    public Task<int> TrimActiveDevicesAsync(OrganizationId organizationId, MemberId memberId, int maxActive, CancellationToken ct = default)
    {
        lock (_gate)
        {
            HashSet<Guid> excess =
            [
                .. _rows
                    .Where(r => r.OrganizationId == organizationId && r.MemberId == memberId && !_invalidated.Contains(r.Id))
                    .OrderByDescending(r => r.UpdatedAt)
                    .Skip(maxActive)
                    .Select(r => r.Id),
            ];
            return Task.FromResult(this.Invalidate(r => r.OrganizationId == organizationId && excess.Contains(r.Id)));
        }
    }

    private int Invalidate(Func<PushDeviceRecord, bool> match)
    {
        lock (_gate)
        {
            int count = 0;
            DateTimeOffset now = this.Now();
            for (int i = 0; i < _rows.Count; i++)
            {
                if (!_invalidated.Contains(_rows[i].Id) && match(_rows[i]))
                {
                    _ = _invalidated.Add(_rows[i].Id);
                    _rows[i] = _rows[i] with { UpdatedAt = now };
                    count++;
                }
            }

            return count;
        }
    }

    // Strictly increasing clock so "oldest by updated_at" is deterministic.
    private DateTimeOffset Now() => new DateTimeOffset(2026, 12, 18, 0, 0, 0, TimeSpan.Zero).AddMilliseconds(Interlocked.Increment(ref _tick));
}
