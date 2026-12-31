// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Friends;

namespace Nx.Server.TestDoubles.Omnichannel;

/// <summary>
/// Thread-safe in-memory <see cref="IChannelFriendRequestStore"/>. It applies the same order as the SQL store: cooldown, then daily cap, then insert,
/// and filters every method by organization.
/// </summary>
public sealed class InMemoryChannelFriendRequestStore : IChannelFriendRequestStore
{
    private readonly Lock _gate = new();
    private readonly List<ChannelFriendRequestRecord> _rows = [];
    private readonly List<AuditLogEntry> _audits = [];
    private readonly HashSet<(OrganizationId OrganizationId, Guid ChannelAccountId)>? _knownAccounts;
    private readonly IConnectorCommandStore? _commands;

    /// <summary>Initializes a store that accepts every channel account.</summary>
    public InMemoryChannelFriendRequestStore()
    {
    }

    /// <summary>Initializes a store that accepts every channel account and clears expired commands in <paramref name="commands"/>.</summary>
    /// <param name="commands">The connector command store whose expired commands are overwritten, as the SQL store does in one transaction.</param>
    public InMemoryChannelFriendRequestStore(IConnectorCommandStore commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        _commands = commands;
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

    /// <summary>Gets a snapshot of the audit entries appended together with a reservation.</summary>
    public IReadOnlyList<AuditLogEntry> Audits
    {
        get
        {
            lock (_gate)
            {
                return [.. _audits];
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether appending the audit entry fails, which rolls the reservation back.</summary>
    public bool FailAudit { get; set; }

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
    public Task<ChannelFriendReservation> TryReserveAsync(ChannelFriendRequestRecord row, AuditLogEntry audit, int dailyCap, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Kind == ChannelFriendRequestKind.Undo)
        {
            throw new ArgumentException("An undo row is reserved with TryReserveUndoAsync.", nameof(row));
        }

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

            this.Append(row, audit);
            return Task.FromResult(ChannelFriendReservation.Reserved);
        }
    }

    /// <inheritdoc />
    public Task<ChannelFriendReservation> TryReserveUndoAsync(ChannelFriendRequestRecord undoRow, AuditLogEntry audit, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(undoRow);
        lock (_gate)
        {
            if (_knownAccounts is not null && !_knownAccounts.Contains((undoRow.OrganizationId, undoRow.ChannelAccountId)))
            {
                return Task.FromResult(ChannelFriendReservation.AccountNotFound);
            }

            if (undoRow.Kind != ChannelFriendRequestKind.Undo || undoRow.RelatedRequestId is not Guid targetId || undoRow.ProviderUserId is null)
            {
                return Task.FromResult(ChannelFriendReservation.TargetNotUndoable);
            }

            bool targetOk = _rows.Any(r => r.OrganizationId == undoRow.OrganizationId
                && r.Id == targetId
                && r.ChannelAccountId == undoRow.ChannelAccountId
                && r.Kind == ChannelFriendRequestKind.Send
                && r.Status == ChannelFriendRequestStatus.Sent
                && string.Equals(r.ProviderUserId, undoRow.ProviderUserId, StringComparison.Ordinal));
            bool inFlight = _rows.Any(r => r.OrganizationId == undoRow.OrganizationId
                && r.ChannelAccountId == undoRow.ChannelAccountId
                && r.Kind == ChannelFriendRequestKind.Undo
                && r.RelatedRequestId == targetId
                && r.Status == ChannelFriendRequestStatus.Pending);
            if (!targetOk || inFlight)
            {
                return Task.FromResult(ChannelFriendReservation.TargetNotUndoable);
            }

            this.Append(undoRow, audit);
            return Task.FromResult(ChannelFriendReservation.Reserved);
        }
    }

    private void Append(ChannelFriendRequestRecord row, AuditLogEntry audit)
    {
        ArgumentNullException.ThrowIfNull(audit);
        if (this.FailAudit)
        {
            throw new InvalidOperationException("audit down");
        }

        _rows.Add(row);
        _audits.Add(audit);
    }

    /// <inheritdoc />
    public Task<bool> CompleteUndoAsync(OrganizationId organizationId, Guid undoRequestId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        lock (_gate)
        {
            int undoIndex = _rows.FindIndex(r => r.OrganizationId == organizationId
                && r.Id == undoRequestId
                && r.Kind == ChannelFriendRequestKind.Undo
                && (r.Status == ChannelFriendRequestStatus.Pending
                    || (r.Status == ChannelFriendRequestStatus.Failed && r.ErrorCode == ChannelFriendRequestPolicy.ExpiredErrorCode)));
            if (undoIndex < 0)
            {
                return Task.FromResult(false);
            }

            Guid? targetId = _rows[undoIndex].RelatedRequestId;
            if (_rows[undoIndex].Status == ChannelFriendRequestStatus.Pending)
            {
                _rows[undoIndex] = _rows[undoIndex] with { Status = ChannelFriendRequestStatus.Withdrawn, UpdatedAt = nowUtc };
            }

            int sendIndex = _rows.FindIndex(r => r.OrganizationId == organizationId
                && r.Id == targetId
                && r.Kind == ChannelFriendRequestKind.Send
                && r.Status == ChannelFriendRequestStatus.Sent);
            if (sendIndex < 0)
            {
                return Task.FromResult(false);
            }

            _rows[sendIndex] = _rows[sendIndex] with { Status = ChannelFriendRequestStatus.Withdrawn, UpdatedAt = nowUtc };
            return Task.FromResult(true);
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
    public async Task<int> ExpireStaleAsync(OrganizationId organizationId, Guid? channelAccountId, DateTimeOffset nowUtc, TimeSpan commandLifetime, TimeSpan grace, CancellationToken ct = default)
    {
        List<Guid> expired = [];
        lock (_gate)
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                ChannelFriendRequestRecord r = _rows[i];
                if (r.OrganizationId == organizationId
                    && (channelAccountId is null || r.ChannelAccountId == channelAccountId)
                    && r.Status == ChannelFriendRequestStatus.Pending
                    && r.CreatedAt <= nowUtc - commandLifetime - grace)
                {
                    _rows[i] = r with { Status = ChannelFriendRequestStatus.Failed, ErrorCode = ChannelFriendRequestPolicy.ExpiredErrorCode, UpdatedAt = nowUtc };
                    expired.Add(r.Id);
                }
            }
        }

        if (_commands is not null)
        {
            foreach (Guid id in expired)
            {
                await _commands.UpdateConnectorCommandAsync(organizationId, id, ConnectorCommandState.Expired, "{\"status\":\"expired\"}", ct).ConfigureAwait(false);
            }
        }

        return expired.Count;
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
