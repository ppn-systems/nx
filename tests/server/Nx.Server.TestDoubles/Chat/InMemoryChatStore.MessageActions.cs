// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Contracts.Chat.Messages;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Server.TestDoubles.Chat;

public sealed partial class InMemoryChatStore
{
    /// <summary>Gets the room head (<c>last_seq</c>) of a seeded room, or 0 when the room is unknown; lets tests assert sequence consumption.</summary>
    public long GetRoomLastSeq(OrganizationId organizationId, RoomId roomId)
    {
        lock (_gate)
        {
            return _rooms.TryGetValue((organizationId, roomId), out RoomRecord? room) ? room.LastSeq : 0;
        }
    }

    /// <summary>Seeds an already committed message (and raises the room head to at least its sequences) without going through the send path.</summary>
    public void SeedMessage(MessageRecord message)
    {
        ArgumentNullException.ThrowIfNull(message);
        lock (_gate)
        {
            (OrganizationId, RoomId) key = (message.OrganizationId, message.RoomId);
            _messages[key].Add(message);
            RoomRecord room = _rooms[key];
            long head = Math.Max(message.RoomSeq, message.ModSeq);
            if (room.LastSeq < head)
            {
                _rooms[key] = room with { LastSeq = head };
            }
        }
    }

    /// <summary>Makes two members friends without the request and accept flow.</summary>
    public void SeedFriendship(OrganizationId organizationId, MemberId first, MemberId second, DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            (MemberId low, MemberId high) = ChatDomainPolicy.OrderDirectPairCanonical(first, second);
            _friendships[(organizationId, low, high)] = nowUtc;
        }
    }

    /// <summary>Returns the stored row of a message, or <see langword="null"/> when unknown.</summary>
    public MessageRecord? GetStoredMessage(OrganizationId organizationId, RoomId roomId, MessageId messageId)
    {
        lock (_gate)
        {
            return _messages.TryGetValue((organizationId, roomId), out List<MessageRecord>? msgs)
                ? msgs.Find(m => m.Id == messageId)
                : null;
        }
    }

    /// <inheritdoc />
    public Task<MessageMutationResult> EditMessageAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        string newBody,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!this.TryFindForMutation(organizationId, roomId, messageId, out RoomRecord? room, out List<MessageRecord>? msgs, out int idx))
            {
                return Task.FromResult(new MessageMutationResult(MessageMutationStatus.NotFound, null, MessageHiddenMembers.Nobody));
            }

            MessageRecord current = msgs![idx];
            if (!this.MayStillPost(organizationId, room!, actorId))
            {
                return Task.FromResult(new MessageMutationResult(MessageMutationStatus.PostForbidden, null, MessageHiddenMembers.Nobody));
            }

            MessageMutationDecision decision = MessageMutationPolicy.DecideEdit(this.ToSubject(current), actorId, newBody, nowUtc);
            if (decision.Status != MessageMutationStatus.Updated)
            {
                return Task.FromResult(new MessageMutationResult(decision.Status, null, MessageHiddenMembers.Nobody));
            }

            long modSeq = room!.LastSeq + 1;
            _rooms[(organizationId, roomId)] = room with { LastSeq = modSeq };
            MessageRecord updated = current with { Body = newBody, EditedAt = nowUtc, ModSeq = modSeq };
            msgs[idx] = updated;
            return Task.FromResult(new MessageMutationResult(MessageMutationStatus.Updated, updated, this.HiddenFrom(updated)));
        }
    }

    /// <inheritdoc />
    public Task<MessageMutationResult> RecallMessageAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        bool canRecallOwn,
        bool canRemoveOthers,
        TimeSpan authorWindow,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!this.TryFindForMutation(organizationId, roomId, messageId, out RoomRecord? room, out List<MessageRecord>? msgs, out int idx))
            {
                return Task.FromResult(new MessageMutationResult(MessageMutationStatus.NotFound, null, MessageHiddenMembers.Nobody));
            }

            MessageRecord current = msgs![idx];
            MessageMutationDecision decision = MessageMutationPolicy.DecideRecall(this.ToSubject(current), actorId, canRecallOwn, canRemoveOthers, authorWindow, nowUtc);
            if (decision.Status != MessageMutationStatus.Updated)
            {
                return Task.FromResult(new MessageMutationResult(decision.Status, null, MessageHiddenMembers.Nobody));
            }

            long modSeq = room!.LastSeq + 1;
            _rooms[(organizationId, roomId)] = room with { LastSeq = modSeq };
            MessageRecord updated = current with
            {
                Body = null,
                RecalledAt = nowUtc,
                PinnedAt = null,
                AttachmentObjectId = null,
                AttachmentFileName = string.Empty,
                AttachmentContentType = string.Empty,
                AttachmentSizeBytes = 0,
                AttachmentWidth = 0,
                AttachmentHeight = 0,
                ModSeq = modSeq,
            };
            msgs[idx] = updated;
            _ = _polls.Remove((organizationId, messageId));

            // The recalled message's mentions are gone, so the members it named are recounted.
            foreach (MemberId mentioned in current.MentionIds)
            {
                if (_members.TryGetValue((organizationId, roomId, mentioned), out RoomMemberRecord? member))
                {
                    _members[(organizationId, roomId, mentioned)] = member with
                    {
                        MentionCount = this.CountOwnMentions(organizationId, msgs, member, nowUtc),
                    };
                }
            }

            return Task.FromResult(new MessageMutationResult(MessageMutationStatus.Updated, updated, MessageHiddenMembers.Nobody));
        }
    }

    // Mirrors the posting rules PostgresMessageMutationStore reads with the message lock. The caller holds the gate.
    private bool MayStillPost(OrganizationId organizationId, RoomRecord room, MemberId actorId)
        => room.ArchivedAt is null
            && _members.TryGetValue((organizationId, room.Id, actorId), out RoomMemberRecord? member)
            && RoomAuthorizer.CanPostUnderRoomPolicy(room.Kind, room.PostPolicy, room.MemberPermissions, member.Role)
            && (!this.TryGetDirectPeer(organizationId, room.Id, actorId, out MemberId peer) || this.CanSendDirectMessage(organizationId, actorId, peer));

    // Mirrors MessageHydrationSql.ListMembersWhoMayNotSeeMessage. The caller holds the gate.
    private MessageHiddenMembers HiddenFrom(MessageRecord message)
    {
        List<MemberId> hidden = [];
        foreach (((OrganizationId organizationId, RoomId roomId, MemberId memberId), RoomMemberRecord member) in _members)
        {
            if (organizationId == message.OrganizationId
                && roomId == message.RoomId
                && (member.ClearedBeforeSeq >= message.RoomSeq || _hiddenMessages.Contains((organizationId, memberId, message.Id))))
            {
                hidden.Add(memberId);
            }
        }

        return new MessageHiddenMembers(hidden);
    }

    private MessageMutationSubject ToSubject(MessageRecord record)
        => new(
            record.SenderId,
            record.Kind,
            record.CreatedAt,
            record.RecalledAt,
            record.ExpiresAt,
            record.AttachmentObjectId is not null,
            record.Body,
            _polls.ContainsKey((record.OrganizationId, record.Id)),
            record.RemovedFile != RemovedFileKind.None);

    private bool TryFindForMutation(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        out RoomRecord? room,
        out List<MessageRecord>? msgs,
        out int idx)
    {
        idx = -1;
        if (!_rooms.TryGetValue((organizationId, roomId), out room)
            || !_messages.TryGetValue((organizationId, roomId), out msgs))
        {
            msgs = null;
            return false;
        }

        idx = msgs.FindIndex(m => m.Id == messageId);
        return idx >= 0;
    }
}
