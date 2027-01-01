// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Polls;

namespace Nx.Server.TestDoubles.Omnichannel;

/// <summary>The ledger of poll acts in memory, with the same rules as the PostgreSQL one; it writes its commands to another store.</summary>
public sealed class InMemoryChannelPollActionStore : IChannelPollActionStore
{
    private readonly System.Threading.Lock _gate = new();
    private readonly Dictionary<(OrganizationId Organization, Guid Id), ChannelPollActionRecord> _rows = [];
    private readonly IConnectorCommandStore _commands;
    private readonly Dictionary<Guid, (DateTimeOffset UpdatedAt, long? ProviderPollId)> _changes = [];

    public InMemoryChannelPollActionStore(IConnectorCommandStore commands) => _commands = commands;

    /// <summary>The version a reservation compares with; <see langword="null"/> accepts every version.</summary>
    public Func<Guid, long, int?>? PollVersion { get; set; }

    public List<AuditLogEntry> Audits { get; } = [];

    /// <summary>The id of the poll a finished create was stored with.</summary>
    public long? ProviderPollIdOf(Guid id)
    {
        lock (_gate)
        {
            return _changes.TryGetValue(id, out (DateTimeOffset UpdatedAt, long? ProviderPollId) change) ? change.ProviderPollId : null;
        }
    }

    public IReadOnlyList<ChannelPollActionRecord> Rows
    {
        get
        {
            lock (_gate)
            {
                return [.. _rows.Values.OrderBy(static r => r.CreatedAt)];
            }
        }
    }

    public async Task<ChannelPollReservation> ReserveAsync(
        ChannelPollActionRecord row,
        ConnectorCommandRecord command,
        AuditLogEntry audit,
        int? expectedVersion,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        lock (_gate)
        {
            if (this.Find(row.OrganizationId, row.RequestedByMemberId, row.ClientRequestId) is not null)
            {
                return new ChannelPollReservation(ChannelPollReservationOutcome.Duplicate);
            }

            if (_rows.Values.Any(r => r.OrganizationId == row.OrganizationId
                && r.ConversationId == row.ConversationId
                && r.Status == ChannelPollActionStatus.Pending
                && (row.Kind == ChannelPollActionKind.Create ? r.Kind == ChannelPollActionKind.Create : r.PollSeq == row.PollSeq)))
            {
                return new ChannelPollReservation(ChannelPollReservationOutcome.Busy);
            }

            ChannelPollActionHistory[] recent = [.. _rows.Values
                .Where(r => r.OrganizationId == row.OrganizationId && r.ChannelAccountId == row.ChannelAccountId && row.CreatedAt - r.CreatedAt < ChannelPollActionPolicy.Window)
                .Select(r => new ChannelPollActionHistory(r.Kind, r.Status, r.ConversationId, r.CreatedAt, _changes.TryGetValue(r.Id, out (DateTimeOffset UpdatedAt, long? ProviderPollId) change) ? change.UpdatedAt : r.CreatedAt))];
            if (ChannelPollActionPolicy.Refusal(recent, row.Kind, row.ConversationId, row.CreatedAt) is { } refusal)
            {
                return new ChannelPollReservation(ChannelPollReservationOutcome.Limited, Refusal: refusal);
            }

            if (expectedVersion is { } expected && this.PollVersion?.Invoke(row.ConversationId, row.PollSeq ?? 0) is { } version && version != expected)
            {
                return new ChannelPollReservation(ChannelPollReservationOutcome.Stale);
            }

            _rows.Add((row.OrganizationId, row.Id), row);
            this.Audits.Add(audit);
        }

        _ = await _commands.CreateConnectorCommandAsync(command, ct).ConfigureAwait(false);
        return new ChannelPollReservation(ChannelPollReservationOutcome.Reserved);
    }

    public Task<ChannelPollActionRecord?> GetByClientRequestAsync(OrganizationId organizationId, MemberId memberId, Guid clientRequestId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(this.Find(organizationId, memberId, clientRequestId));
        }
    }

    public Task<ChannelPollActionRecord?> GetAsync(OrganizationId organizationId, Guid id, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_rows.GetValueOrDefault((organizationId, id)));
        }
    }

    public Task<bool> HasUnknownActAsync(OrganizationId organizationId, Guid conversationId, long pollSeq, DateTimeOffset since, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_rows.Values.Any(r => r.OrganizationId == organizationId
                && r.ConversationId == conversationId
                && r.PollSeq == pollSeq
                && r.Status == ChannelPollActionStatus.Unknown
                && _changes.TryGetValue(r.Id, out (DateTimeOffset UpdatedAt, long? ProviderPollId) change)
                && change.UpdatedAt >= since));
        }
    }

    public Task<bool> MarkStartedAsync(OrganizationId organizationId, Guid id, DateTimeOffset now, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_rows.TryGetValue((organizationId, id), out ChannelPollActionRecord? row) || row.Status != ChannelPollActionStatus.Pending || row.StartedAt is not null)
            {
                return Task.FromResult(false);
            }

            _rows[(organizationId, id)] = row with { StartedAt = now };
            return Task.FromResult(true);
        }
    }

    public Task<bool> FinishAsync(
        OrganizationId organizationId,
        Guid id,
        ChannelPollActionStatus status,
        long? providerPollId,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_rows.TryGetValue((organizationId, id), out ChannelPollActionRecord? row)
                || !(row.Status == ChannelPollActionStatus.Pending
                    || (row.Status == ChannelPollActionStatus.Unknown
                        && status is ChannelPollActionStatus.Done or ChannelPollActionStatus.Refused or ChannelPollActionStatus.Blocked)))
            {
                return Task.FromResult(false);
            }

            _rows[(organizationId, id)] = row with { Status = status };
            _changes[id] = (now, providerPollId);
            return Task.FromResult(true);
        }
    }

    public async Task<int> ExpireAsync(OrganizationId organizationId, Guid? id, DateTimeOffset createdBefore, DateTimeOffset now, CancellationToken ct = default)
    {
        Guid[] due;
        lock (_gate)
        {
            due = [.. _rows.Values
                .Where(r => r.OrganizationId == organizationId && (id is null || r.Id == id) && r.Status == ChannelPollActionStatus.Pending && r.CreatedAt <= createdBefore)
                .Select(static r => r.Id)];
            foreach (Guid ended in due)
            {
                ChannelPollActionRecord row = _rows[(organizationId, ended)];
                _rows[(organizationId, ended)] = row with
                {
                    Status = row.StartedAt is null ? ChannelPollActionStatus.Expired : ChannelPollActionStatus.Unknown,
                };
                _changes[ended] = (now, null);
            }
        }

        foreach (Guid ended in due)
        {
            await _commands.UpdateConnectorCommandAsync(organizationId, ended, ConnectorCommandState.Expired, """{"status":"expired"}""", ct).ConfigureAwait(false);
        }

        return due.Length;
    }

    private ChannelPollActionRecord? Find(OrganizationId organizationId, MemberId memberId, Guid clientRequestId)
        => _rows.Values.FirstOrDefault(r => r.OrganizationId == organizationId && r.RequestedByMemberId == memberId && r.ClientRequestId == clientRequestId);
}
