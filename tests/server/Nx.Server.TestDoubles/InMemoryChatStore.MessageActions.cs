// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Server.TestDoubles;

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
                return Task.FromResult(new MessageMutationResult(MessageMutationStatus.NotFound, null));
            }

            MessageRecord current = msgs![idx];
            if (current.SenderId != actorId)
            {
                return Task.FromResult(new MessageMutationResult(MessageMutationStatus.NotAuthor, null));
            }

            if (current.Kind != MessageKind.User
                || current.RecalledAt is not null
                || current.AttachmentObjectId is not null
                || (current.ExpiresAt is { } expires && expires <= nowUtc))
            {
                return Task.FromResult(new MessageMutationResult(MessageMutationStatus.NotEditable, null));
            }

            if (string.Equals(current.Body, newBody, StringComparison.Ordinal))
            {
                return Task.FromResult(new MessageMutationResult(MessageMutationStatus.NoOp, null));
            }

            long modSeq = room!.LastSeq + 1;
            _rooms[(organizationId, roomId)] = room with { LastSeq = modSeq };
            MessageRecord updated = current with { Body = newBody, EditedAt = nowUtc, ModSeq = modSeq };
            msgs[idx] = updated;
            return Task.FromResult(new MessageMutationResult(MessageMutationStatus.Updated, updated));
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
                return Task.FromResult(new MessageMutationResult(MessageMutationStatus.NotFound, null));
            }

            MessageRecord current = msgs![idx];
            if (current.Kind != MessageKind.User)
            {
                return Task.FromResult(new MessageMutationResult(MessageMutationStatus.NotEditable, null));
            }

            if (current.RecalledAt is not null)
            {
                return Task.FromResult(new MessageMutationResult(MessageMutationStatus.NoOp, null));
            }

            if (current.SenderId == actorId)
            {
                bool withinWindow = nowUtc - current.CreatedAt <= authorWindow;
                if (!(canRecallOwn && withinWindow) && !canRemoveOthers)
                {
                    return Task.FromResult(new MessageMutationResult(
                        canRecallOwn ? MessageMutationStatus.WindowExpired : MessageMutationStatus.NotAuthor,
                        null));
                }
            }
            else if (!canRemoveOthers)
            {
                return Task.FromResult(new MessageMutationResult(MessageMutationStatus.NotAuthor, null));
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
            return Task.FromResult(new MessageMutationResult(MessageMutationStatus.Updated, updated));
        }
    }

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
