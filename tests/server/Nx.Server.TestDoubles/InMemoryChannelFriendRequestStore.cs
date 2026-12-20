// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Server.TestDoubles;

/// <summary>
/// Thread-safe in-memory <see cref="IChannelFriendRequestStore"/>. It applies the same order as the SQL store: cooldown, then daily cap, then insert,
/// and filters every method by organization.
/// </summary>
public sealed class InMemoryChannelFriendRequestStore : IChannelFriendRequestStore
{
    private readonly Lock _gate = new();
    private readonly List<ChannelFriendRequestRecord> _rows = [];
    private readonly HashSet<(OrganizationId OrganizationId, Guid ChannelAccountId)>? _knownAccounts;

    /// <summary>Initializes a store that accepts every channel account.</summary>
    public InMemoryChannelFriendRequestStore()
    {
    }

    /// <summary>Initializes a store that knows only <paramref name="knownAccounts"/>; any other account reserves as not found.</summary>
    /// <param name="knownAccounts">The accounts that exist.</param>
    public InMemoryChannelFriendRequestStore(HashSet<(OrganizationId OrganizationId, Guid ChannelAccountId)> knownAccounts)
    {
        ArgumentNullException.ThrowIfNull(knownAccounts);
        _knownAccounts = knownAccounts;
    }

    /// <summary>Gets a snapshot of every stored row.</summary>
    public IReadOnlyList<ChannelFriendRequestRecord> Rows
    {
        get
        {
            lock (_gate)
            {
                return [.. _rows];
            }
        }
    }

    /// <summary>Adds a row directly (test seeding), bypassing the limits.</summary>
    /// <param name="row">The row.</param>
    public void Seed(ChannelFriendRequestRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        lock (_gate)
        {
            _rows.Add(row);
        }
    }

    /// <inheritdoc />
    public Task<ChannelFriendReservation> TryReserveAsync(ChannelFriendRequestRecord row, int dailyCap, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        lock (_gate)
        {
            if (_knownAccounts is not null && !_knownAccounts.Contains((row.OrganizationId, row.ChannelAccountId)))
            {
                return Task.FromResult(ChannelFriendReservation.AccountNotFound);
            }

            if (row.Kind == ChannelFriendRequestKind.Send
                && _rows.Any(r => r.OrganizationId == row.OrganizationId
                    && r.ChannelAccountId == row.ChannelAccountId
                    && r.Kind == ChannelFriendRequestKind.Send
                    && r.ProviderUserId == row.ProviderUserId
                    && r.CreatedAt > nowUtc - ChannelFriendRequestPolicy.Cooldown))
            {
                return Task.FromResult(ChannelFriendReservation.CooldownActive);
            }

            int used = _rows.Count(r => r.OrganizationId == row.OrganizationId
                && r.ChannelAccountId == row.ChannelAccountId
                && r.Kind == row.Kind
                && r.CreatedAt > nowUtc - ChannelFriendRequestPolicy.Window);
            if (used >= dailyCap)
            {
                return Task.FromResult(ChannelFriendReservation.DailyCapReached);
            }

            _rows.Add(row);
            return Task.FromResult(ChannelFriendReservation.Reserved);
        }
    }

    /// <inheritdoc />
    public Task<ChannelFriendRequestRecord?> GetAsync(OrganizationId organizationId, Guid id, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_rows.FirstOrDefault(r => r.OrganizationId == organizationId && r.Id == id));
        }
    }

    /// <inheritdoc />
    public Task<ChannelFriendBlockStreak> GetBlockStreakAsync(OrganizationId organizationId, Guid channelAccountId, DateTimeOffset sinceUtc, CancellationToken ct = default)
    {
        lock (_gate)
        {
            ChannelFriendRequestRecord[] blocked =
            [
                .. _rows.Where(r => r.OrganizationId == organizationId
                    && r.ChannelAccountId == channelAccountId
                    && r.Status == ChannelFriendRequestStatus.Blocked
                    && r.CreatedAt > sinceUtc),
            ];
            return Task.FromResult(new ChannelFriendBlockStreak(
                blocked.Length,
                blocked.Length == 0 ? null : blocked.Max(static r => r.UpdatedAt)));
        }
    }

    /// <inheritdoc />
    public Task<bool> SetOutcomeAsync(
        OrganizationId organizationId,
        Guid id,
        ChannelFriendRequestStatus status,
        string? providerUserId,
        string? errorCode,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            int index = _rows.FindIndex(r => r.OrganizationId == organizationId && r.Id == id && r.Status == ChannelFriendRequestStatus.Pending);
            if (index < 0)
            {
                return Task.FromResult(false);
            }

            _rows[index] = _rows[index] with
            {
                Status = status,
                ProviderUserId = providerUserId ?? _rows[index].ProviderUserId,
                ErrorCode = errorCode,
                UpdatedAt = nowUtc,
            };
            return Task.FromResult(true);
        }
    }
}
