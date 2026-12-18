// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Abstractions.Chat;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.C2S;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Handlers.Internal;

/// <summary>
/// Centralized wire-to-domain and domain-to-wire mappers for internal chat packets and realtime pushes.
/// </summary>
internal static class ChatWireMapper
{
    public static CreateChannelCommand ToCreateChannelCommand(CreateChannel packet)
        => new()
        {
            Kind = packet.Kind,
            Name = packet.Name,
            Topic = packet.Topic,
            PostPolicy = packet.PostPolicy,
            InitialMemberIds = ToMemberIdList(packet.InitialMemberIds),
        };

    public static SendMessageCommand ToSendMessageCommand(SendMessage packet)
        => new()
        {
            RoomId = new RoomId(packet.RoomId),
            ClientMessageId = packet.ClientMessageId,
            ReplyToMessageId = packet.ReplyToMessageId == Guid.Empty ? null : new MessageId(packet.ReplyToMessageId),
            Body = packet.Body,
            MentionIds = ToMemberIdList(packet.MentionIds),
            MentionAll = packet.MentionAll,
        };

    public static IReadOnlyList<MemberId> ToMemberIdList(Guid[]? ids)
    {
        if (ids is null || ids.Length == 0)
        {
            return [];
        }

        MemberId[] result = new MemberId[ids.Length];
        for (int i = 0; i < ids.Length; i++)
        {
            result[i] = new MemberId(ids[i]);
        }

        return result;
    }

    public static RoomSummaryWire[] ToWireRoomSummaries(IReadOnlyList<RoomSummaryRecord> rooms)
    {
        if (rooms.Count == 0)
        {
            return [];
        }

        RoomSummaryWire[] wires = new RoomSummaryWire[rooms.Count];
        for (int i = 0; i < rooms.Count; i++)
        {
            RoomSummaryRecord r = rooms[i];
            wires[i] = new RoomSummaryWire
            {
                RoomId = r.RoomId.Value,
                Kind = r.Kind,
                Name = r.Name,
                Topic = r.Topic,
                PeerMemberId = r.PeerMemberId?.Value ?? Guid.Empty,
                LastSeq = r.LastSeq,
                MetadataVersion = r.MetadataVersion,
                MemberCount = r.MemberCount,
                MyRole = r.MyRole,
                LastReadSeq = r.LastReadSeq,
                MentionCount = r.MentionCount,
                UnreadCountCapped = r.UnreadCountCapped,
                AllMentionCountCapped = r.AllMentionCountCapped,
            };
        }

        return wires;
    }

    public static MessageWire ToWireMessage(MessageRecord record)
    {
        Guid[] mentionIds = record.MentionIds.Count == 0 ? [] : new Guid[record.MentionIds.Count];
        for (int i = 0; i < record.MentionIds.Count; i++)
        {
            mentionIds[i] = record.MentionIds[i].Value;
        }

        return new MessageWire
        {
            MessageId = record.Id.Value,
            RoomId = record.RoomId.Value,
            RoomSeq = record.RoomSeq,
            ModSeq = record.ModSeq,
            SenderId = record.SenderId.Value,
            ClientMessageId = record.ClientMessageId ?? Guid.Empty,
            Kind = record.Kind == MessageKind.System ? MessageKind.System : MessageKind.User,
            ReplyToMessageId = record.ReplyToMessageId?.Value ?? Guid.Empty,
            Body = record.RecalledAt is not null ? string.Empty : (record.Body ?? string.Empty),
            MentionIds = mentionIds,
            MentionAll = record.MentionAll,
            CreatedAtUnixMs = record.CreatedAt.ToUnixTimeMilliseconds(),
            EditedAtUnixMs = record.EditedAt?.ToUnixTimeMilliseconds() ?? 0L,
            IsRecalled = record.RecalledAt is not null,
        };
    }

    public static MessageWire[] ToWireMessages(IReadOnlyList<MessageRecord> messages)
    {
        if (messages.Count == 0)
        {
            return [];
        }

        MessageWire[] wires = new MessageWire[messages.Count];
        for (int i = 0; i < messages.Count; i++)
        {
            wires[i] = ToWireMessage(messages[i]);
        }

        return wires;
    }
}
