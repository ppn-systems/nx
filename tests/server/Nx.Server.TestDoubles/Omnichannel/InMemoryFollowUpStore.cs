// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.FollowUps;

namespace Nx.Server.TestDoubles.Omnichannel;

/// <summary>
/// In-memory <see cref="IFollowUpStore"/> over the conversations of <see cref="InMemoryOmnichannelStore"/>. It knows no
/// roles and no push: <see cref="FireAsync"/> tells every member.
/// </summary>
public sealed class InMemoryFollowUpStore : IFollowUpStore
{
    private readonly System.Threading.Lock _gate = new();
    private readonly InMemoryOmnichannelStore _conversations;
    private readonly List<Row> _rows = [];

    /// <summary>Initializes a new <see cref="InMemoryFollowUpStore"/>.</summary>
    public InMemoryFollowUpStore(InMemoryOmnichannelStore conversations)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        _conversations = conversations;
    }

    /// <inheritdoc />
    public Task<FollowUpList> ListAsync(OrganizationId organizationId, Guid contactId, int finishedLimit, CancellationToken ct = default)
    {
        lock (_gate)
        {
            FollowUpRecord[] finished = [.. _rows
                .Where(r => r.Organization == organizationId && r.Record.ContactId == contactId && r.Record.DoneAt is not null)
                .Select(static r => r.Record)
                .OrderByDescending(static r => r.DoneAt)
                .ThenByDescending(static r => r.Id)
                .Take(finishedLimit)];
            return Task.FromResult(new FollowUpList(this.OpenOf(organizationId, contactId)?.Record, finished));
        }
    }

    /// <inheritdoc />
    public Task<FollowUpRecord?> GetAsync(OrganizationId organizationId, Guid followUpId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(this.Find(organizationId, followUpId)?.Record);
        }
    }

    /// <inheritdoc />
    public async Task<FollowUpWrite> SetAsync(
        OrganizationId organizationId,
        Guid conversationId,
        FollowUpInput input,
        MemberId createdBy,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        ConversationRecord? conversation = await _conversations.GetConversationAsync(organizationId, conversationId, ct).ConfigureAwait(false);
        if (conversation is null)
        {
            return new FollowUpWrite(OpStatus.NotFound, Guid.Empty, null);
        }

        if (conversation.Kind != ChannelConversationKind.Direct)
        {
            return new FollowUpWrite(OpStatus.Invalid, Guid.Empty, null);
        }

        lock (_gate)
        {
            _ = this.OpenOf(organizationId, conversation.ContactId) is { } open && Close(open);
            FollowUpRecord made = this.Add(organizationId, conversation.ContactId, conversationId, input, createdBy, now);
            return new FollowUpWrite(OpStatus.Ok, made.ContactId, made);
        }
    }

    /// <inheritdoc />
    /// <remarks>It knows no contacts, so it takes any contact that has no conversation.</remarks>
    public Task<FollowUpWrite> SetForContactAsync(
        OrganizationId organizationId,
        Guid contactId,
        FollowUpInput input,
        MemberId createdBy,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        if (_conversations.SnapshotConversations(organizationId).Any(c => c.ContactId == contactId))
        {
            return Task.FromResult(new FollowUpWrite(OpStatus.Conflict, contactId, null));
        }

        lock (_gate)
        {
            _ = this.OpenOf(organizationId, contactId) is { } open && Close(open);
            return Task.FromResult(new FollowUpWrite(OpStatus.Ok, contactId, this.Add(organizationId, contactId, Guid.Empty, input, createdBy, now)));
        }
    }

    /// <inheritdoc />
    public Task<FollowUpWrite> FinishAsync(
        OrganizationId organizationId,
        Guid followUpId,
        int version,
        MemberId by,
        FollowUpInput? following,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (this.Find(organizationId, followUpId) is not { } row)
            {
                return Task.FromResult(new FollowUpWrite(OpStatus.NotFound, Guid.Empty, null));
            }

            Guid contactId = row.Record.ContactId;
            if (!row.IsOpen || row.Record.Version != version)
            {
                return Task.FromResult(new FollowUpWrite(OpStatus.Stale, contactId, this.OpenOf(organizationId, contactId)?.Record));
            }

            row.Record = row.Record with { DoneAt = now, DoneByMemberId = by.Value, Version = version + 1 };
            FollowUpRecord? made = following is { } input
                ? this.Add(organizationId, contactId, input.ConversationId == Guid.Empty ? row.Record.ConversationId : input.ConversationId, input, by, now)
                : null;
            return Task.FromResult(new FollowUpWrite(OpStatus.Ok, contactId, made));
        }
    }

    /// <inheritdoc />
    public Task<FollowUpWrite> CancelAsync(
        OrganizationId organizationId,
        Guid followUpId,
        int version,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (this.Find(organizationId, followUpId) is not { } row)
            {
                return Task.FromResult(new FollowUpWrite(OpStatus.NotFound, Guid.Empty, null));
            }

            Guid contactId = row.Record.ContactId;
            if (!row.IsOpen || row.Record.Version != version)
            {
                return Task.FromResult(new FollowUpWrite(OpStatus.Stale, contactId, this.OpenOf(organizationId, contactId)?.Record));
            }

            _ = Close(row);
            return Task.FromResult(new FollowUpWrite(OpStatus.Ok, contactId, null));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DueFollowUp>> ListDueAsync(
        OrganizationId organizationId,
        DateTimeOffset now,
        DueFollowUp? after,
        int limit,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<DueFollowUp> due = [.. _rows
                .Where(r => r.Organization == organizationId && r.IsOpen && !r.Fired && r.Record.DueAt <= now)
                .Select(static r => new DueFollowUp(r.Record.Id, r.Record.DueAt))
                .Where(d => after is not { } last || d.DueAt > last.DueAt || (d.DueAt == last.DueAt && d.Id.CompareTo(last.Id) > 0))
                .OrderBy(static d => d.DueAt)
                .ThenBy(static d => d.Id)
                .Take(limit)];
            return Task.FromResult(due);
        }
    }

    /// <inheritdoc />
    public Task<FollowUpRecord?> FireAsync(OrganizationId organizationId, Guid followUpId, DateTimeOffset now, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (this.Find(organizationId, followUpId) is not { IsOpen: true, Fired: false } row || row.Record.DueAt > now)
            {
                return Task.FromResult<FollowUpRecord?>(null);
            }

            row.Fired = true;
            return Task.FromResult<FollowUpRecord?>(row.Record);
        }
    }

    // What a contact merge does: the follow-ups move, and of the open ones the earliest due stays.
    internal (bool Changed, FollowUpRecord? Open) Merge(OrganizationId organizationId, Guid survivorId, IReadOnlyList<Guid> sourceIds)
    {
        lock (_gate)
        {
            Row[] open = [.. _rows
                .Where(r => r.Organization == organizationId && r.IsOpen && (r.Record.ContactId == survivorId || sourceIds.Contains(r.Record.ContactId)))
                .OrderBy(static r => r.Record.DueAt)
                .ThenBy(static r => r.Record.Id)];
            foreach (Row later in open.Skip(1))
            {
                _ = Close(later);
            }

            bool changed = open.Length > 1;
            foreach (Row row in _rows.Where(r => r.Organization == organizationId && sourceIds.Contains(r.Record.ContactId)))
            {
                row.Record = row.Record with { ContactId = survivorId };
                changed = true;
            }

            return changed ? (true, this.OpenOf(organizationId, survivorId)?.Record) : (false, null);
        }
    }

    private static bool Close(Row row)
    {
        row.Cancelled = true;
        row.Record = row.Record with { Version = row.Record.Version + 1 };
        return true;
    }

    private Row? Find(OrganizationId organizationId, Guid followUpId)
        => _rows.Find(r => r.Organization == organizationId && r.Record.Id == followUpId);

    private Row? OpenOf(OrganizationId organizationId, Guid contactId)
        => _rows.Find(r => r.Organization == organizationId && r.Record.ContactId == contactId && r.IsOpen);

    private FollowUpRecord Add(
        OrganizationId organizationId,
        Guid contactId,
        Guid conversationId,
        FollowUpInput input,
        MemberId createdBy,
        DateTimeOffset now)
    {
        FollowUpRecord made = new()
        {
            Id = Guid.CreateVersion7(),
            ContactId = contactId,
            ConversationId = conversationId,
            Kind = input.Kind,
            Note = input.Note,
            DueAt = input.DueAt,
            MemberId = input.MemberId,
            CreatedByMemberId = createdBy.Value,
            CreatedAt = now,
            Version = 1,
        };
        _rows.Add(new Row(organizationId, made));
        return made;
    }

    private sealed class Row(OrganizationId organization, FollowUpRecord record)
    {
        public OrganizationId Organization { get; } = organization;

        public FollowUpRecord Record { get; set; } = record;

        public bool Cancelled { get; set; }

        public bool Fired { get; set; }

        public bool IsOpen => !this.Cancelled && this.Record.DoneAt is null;
    }
}
