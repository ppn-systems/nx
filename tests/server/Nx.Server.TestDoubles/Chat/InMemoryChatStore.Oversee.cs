// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;

namespace Nx.Server.TestDoubles.Chat;

public sealed partial class InMemoryChatStore
{
    private readonly List<AuditLogEntry> _overseeAudits = [];

    /// <summary>
    /// Optional fault seam invoked with the audit row before it is stored. When it throws, the oversee call throws
    /// and neither the audit row nor any data is returned (mirrors a failed audit INSERT rolling the transaction back).
    /// </summary>
    public Action<AuditLogEntry>? OverseeAuditHook { get; set; }

    /// <summary>Rewrites the stored message with <paramref name="roomSeq"/> in place (test seam for recalled/expired rows).</summary>
    public void RewriteMessage(OrganizationId organizationId, RoomId roomId, long roomSeq, Func<MessageRecord, MessageRecord> rewrite)
    {
        ArgumentNullException.ThrowIfNull(rewrite);
        lock (_gate)
        {
            List<MessageRecord> msgs = _messages[(organizationId, roomId)];
            int idx = msgs.FindIndex(m => m.RoomSeq == roomSeq);
            msgs[idx] = rewrite(msgs[idx]);
        }
    }

    /// <summary>Returns a snapshot of the audit rows written by oversee reads.</summary>
    public IReadOnlyList<AuditLogEntry> OverseeAuditSnapshot()
    {
        lock (_gate)
        {
            return [.. _overseeAudits];
        }
    }

    /// <summary>Returns a snapshot of every member's <c>last_read_seq</c> and <c>mention_count</c> plus the member and outbox row counts.</summary>
    public OverseeSideEffects OverseeSideEffectSnapshot()
    {
        lock (_gate)
        {
            Dictionary<(OrganizationId OrganizationId, RoomId RoomId, MemberId MemberId), (long LastReadSeq, int MentionCount)> state = [];
            foreach (KeyValuePair<(OrganizationId OrganizationId, RoomId RoomId, MemberId MemberId), RoomMemberRecord> kv in _members)
            {
                state[kv.Key] = (kv.Value.LastReadSeq, kv.Value.MentionCount);
            }

            return new OverseeSideEffects(state, _members.Count, _outbox.Count);
        }
    }

    /// <inheritdoc />
    public Task<(bool HasMore, IReadOnlyList<OverseeRoomRecord> Rooms)> ListOverseeRoomsAsync(
        OrganizationId organizationId,
        MemberId overseerId,
        RoomId afterRoomId,
        int limit,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<OverseeRoomRecord> page =
            [
                .. _rooms.Values
                    .Where(r => r.OrganizationId == organizationId
                        && r.Kind is RoomKind.PublicChannel or RoomKind.PrivateChannel
                        && (afterRoomId.IsEmpty || r.Id.Value.CompareTo(afterRoomId.Value) > 0)
                        && !_members.ContainsKey((organizationId, r.Id, overseerId)))
                    .OrderBy(static r => r.Id.Value)
                    .Take(limit + 1)
                    .Select(static r => new OverseeRoomRecord
                    {
                        RoomId = r.Id,
                        Kind = r.Kind,
                        Name = r.Name ?? string.Empty,
                        Topic = r.Topic ?? string.Empty,
                        LastSeq = r.LastSeq,
                        MemberCount = r.MemberCount,
                        IsDeleted = r.ArchivedAt is not null,
                    }),
            ];

            bool hasMore = page.Count > limit;
            if (hasMore)
            {
                page.RemoveAt(page.Count - 1);
            }

            this.AppendOverseeAudit(AuditLogEntry.Create(
                organizationId,
                overseerId,
                AuditAction.ChatOverseeRoomsListed,
                now,
                detailJson: $"{{\"count\":{page.Count},\"afterRoomId\":{(afterRoomId.IsEmpty ? "null" : $"\"{afterRoomId.Value:D}\"")}}}",
                targetKind: AuditTargetKind.None));

            return Task.FromResult<(bool HasMore, IReadOnlyList<OverseeRoomRecord> Rooms)>((hasMore, page));
        }
    }

    /// <inheritdoc />
    public Task<OverseeReadOutcome> ReadOverseeHistoryAsync(
        OrganizationId organizationId,
        MemberId overseerId,
        RoomId roomId,
        long beforeRoomSeq,
        int limit,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room) || room.Kind is not (RoomKind.PublicChannel or RoomKind.PrivateChannel))
            {
                return Task.FromResult(new OverseeReadOutcome(OpStatus.NotFound, false, []));
            }

            if (_members.ContainsKey((organizationId, roomId, overseerId)))
            {
                return Task.FromResult(new OverseeReadOutcome(OpStatus.Conflict, false, []));
            }

            List<MessageRecord> source = _messages.TryGetValue((organizationId, roomId), out List<MessageRecord>? msgs) ? msgs : [];
            List<MessageRecord> page =
            [
                .. source
                    .Where(m => m.RoomSeq < beforeRoomSeq && (m.ExpiresAt is not { } expiry || expiry > now))
                    .OrderByDescending(static m => m.RoomSeq)
                    .Take(limit + 1)
                    .Select(static m => m.RecalledAt is not null ? m with { Body = null } : m),
            ];

            bool hasMore = page.Count > limit;
            if (hasMore)
            {
                page.RemoveAt(page.Count - 1);
            }

            page.Reverse();

            long fromSeq = page.Count > 0 ? page[0].RoomSeq : 0;
            long toSeq = page.Count > 0 ? page[^1].RoomSeq : 0;
            this.AppendOverseeAudit(AuditLogEntry.Create(
                organizationId,
                overseerId,
                AuditAction.ChatOverseeRoomRead,
                now,
                detailJson: $"{{\"beforeSeq\":{beforeRoomSeq},\"limit\":{limit},\"fromSeq\":{fromSeq},\"toSeq\":{toSeq},\"count\":{page.Count}}}",
                targetKind: AuditTargetKind.Room,
                targetId: roomId.Value));

            return Task.FromResult(new OverseeReadOutcome(OpStatus.Ok, hasMore, this.AttachReactions(organizationId, viewer: null, page)));
        }
    }

    private void AppendOverseeAudit(AuditLogEntry entry)
    {
        this.OverseeAuditHook?.Invoke(entry);
        _overseeAudits.Add(entry);
    }
}

/// <summary>Snapshot of state an oversee read must never change: per-member read cursors, member rows and outbox rows.</summary>
/// <param name="ReadState">Per-member <c>last_read_seq</c> and <c>mention_count</c>.</param>
/// <param name="MemberRows">Number of <c>room_member</c> rows.</param>
/// <param name="OutboxRows">Number of notification outbox rows.</param>
public sealed record OverseeSideEffects(
    IReadOnlyDictionary<(OrganizationId OrganizationId, RoomId RoomId, MemberId MemberId), (long LastReadSeq, int MentionCount)> ReadState,
    int MemberRows,
    int OutboxRows);
