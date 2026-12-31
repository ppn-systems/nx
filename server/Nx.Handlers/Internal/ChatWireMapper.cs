// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Abstractions.Chat.Board;
using Nx.Abstractions.Chat.Contacts;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Labels;
using Nx.Contracts.Chat.Labels.C2S;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Oversee;
using Nx.Contracts.Chat.Polls;
using Nx.Contracts.Chat.Polls.C2S;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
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
            AttachmentObjectId = packet.AttachmentObjectId == Guid.Empty ? null : new StorageObjectId(packet.AttachmentObjectId),
        };

    public static CreatePollCommand ToCreatePollCommand(CreatePoll packet)
        => new()
        {
            RoomId = new RoomId(packet.RoomId),
            ClientMessageId = packet.ClientMessageId,
            Question = packet.Question,
            Options = packet.Options,
            Multiple = packet.Multiple,
            Anonymous = packet.Anonymous,
            ClosesAtUnixMs = packet.ClosesAtUnixMs,
        };

    public static UpsertConversationLabelCommand ToUpsertConversationLabelCommand(UpsertConversationLabel packet)
    {
        return new UpsertConversationLabelCommand
        {
            LabelId = new LabelId(packet.LabelId),
            Name = packet.Name,
            ColorIndex = packet.ColorIndex,
            SortOrder = packet.SortOrder,
            RoomIds = ToTypedIds(packet.RoomIds, static g => new RoomId(g)),
        };
    }

    public static IReadOnlyList<MemberId> ToMemberIdList(Guid[]? ids)
        => ToTypedIds(ids, static g => new MemberId(g));

    public static LabelId[] ToLabelIds(Guid[]? ids)
        => ToTypedIds(ids, static g => new LabelId(g));

    public static MessageId[] ToMessageIds(Guid[]? ids)
        => ToTypedIds(ids, static g => new MessageId(g));

    /// <summary>Copies ids that the reply or the packet they come from does not own.</summary>
    public static Guid[] CopyIds(IReadOnlyList<Guid> ids) => [.. ids];

    private static TId[] ToTypedIds<TId>(Guid[]? ids, Func<Guid, TId> factory)
    {
        if (ids is null || ids.Length == 0)
        {
            return [];
        }

        TId[] result = new TId[ids.Length];
        for (int i = 0; i < ids.Length; i++)
        {
            result[i] = factory(ids[i]);
        }

        return result;
    }

    public static MutualGroupWire[] ToWireMutualGroups(IReadOnlyList<RoomSummaryRecord> rooms)
    {
        if (rooms.Count == 0)
        {
            return [];
        }

        MutualGroupWire[] wires = new MutualGroupWire[rooms.Count];
        for (int i = 0; i < rooms.Count; i++)
        {
            RoomSummaryRecord r = rooms[i];
            wires[i] = new MutualGroupWire
            {
                RoomId = r.RoomId.Value,
                Kind = r.Kind,
                Name = r.Name,
                AvatarObjectId = r.AvatarObjectId?.Value ?? Guid.Empty,
                MemberCount = r.MemberCount,
            };
        }

        return wires;
    }

    public static PublicChannelWire[] ToWirePublicChannels(IReadOnlyList<PublicChannelRecord> channels)
    {
        if (channels.Count == 0)
        {
            return [];
        }

        PublicChannelWire[] wires = new PublicChannelWire[channels.Count];
        for (int i = 0; i < channels.Count; i++)
        {
            PublicChannelRecord channel = channels[i];
            wires[i] = new PublicChannelWire
            {
                RoomId = channel.RoomId.Value,
                Name = channel.Name,
                Topic = channel.Topic,
                MemberCount = channel.MemberCount,
                IsJoined = channel.IsJoined,
            };
        }

        return wires;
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
                MemberCount = r.MemberCount,
                MyRole = r.MyRole,
                LastReadSeq = r.LastReadSeq,
                MentionCount = r.MentionCount,
                UnreadCountCapped = r.UnreadCountCapped,
                AllMentionCountCapped = r.AllMentionCountCapped,
                AvatarObjectId = r.AvatarObjectId?.Value ?? Guid.Empty,
                IsPinned = r.IsPinned,
                MutedUntilUnixMs = r.MutedUntilUnixMs,
                IsHidden = r.IsHidden,
                MemberPermissions = r.MemberPermissions,
                HighlightAdminMessages = r.HighlightAdminMessages,
                AllowNewMemberHistory = r.AllowNewMemberHistory,
                DisappearingSeconds = r.DisappearingSeconds,
                PinnedMessageId = r.PinnedMessageId?.Value ?? Guid.Empty,
                PinnedMessagePreview = RoomPreviewRules.Cut(r.PinnedMessagePreview),
                ManagedUnitKind = r.ManagedUnitKind,
                NotifyLevel = r.NotifyLevel,
                IsSharingBlocked = r.IsSharingBlocked,
                IsClosed = r.IsClosed,
                LastMessageSeq = r.LastMessageSeq,
                LastMessageSenderId = r.LastMessageSenderId?.Value ?? Guid.Empty,
                IsLastMessageSenderErased = r.IsLastMessageSenderErased,
                LastMessagePreview = RoomPreviewRules.Cut(r.LastMessagePreview),
                LastMessageAttachment = r.LastMessageAttachment,
                IsLastMessageRecalled = r.IsLastMessageRecalled,
                LastActivityAtUnixMs = r.LastActivityAt.ToUnixTimeMilliseconds(),
                LastMessageExpiresAtUnixMs = r.LastMessageExpiresAt?.ToUnixTimeMilliseconds() ?? 0L,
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
            SenderMemberId = record.SenderId.Value,
            ClientMessageId = record.ClientMessageId ?? Guid.Empty,
            Kind = record.Kind == MessageKind.System ? MessageKind.System : MessageKind.User,
            ReplyToMessageId = record.ReplyToMessageId?.Value ?? Guid.Empty,
            Body = record.RecalledAt is not null ? string.Empty : (record.Body ?? string.Empty),
            MentionIds = mentionIds,
            MentionAll = record.MentionAll,
            CreatedAtUnixMs = record.CreatedAt.ToUnixTimeMilliseconds(),
            EditedAtUnixMs = record.EditedAt?.ToUnixTimeMilliseconds() ?? 0L,
            IsRecalled = record.RecalledAt is not null,
            IsPinned = record.PinnedAt is not null,
            AttachmentObjectId = record.RecalledAt is not null ? Guid.Empty : (record.AttachmentObjectId?.Value ?? Guid.Empty),
            RemovedFile = record.RecalledAt is null ? record.RemovedFile : RemovedFileKind.None,
            AttachmentFileName = record.RecalledAt is not null ? string.Empty : record.AttachmentFileName,
            AttachmentContentType = record.RecalledAt is not null ? string.Empty : record.AttachmentContentType,
            AttachmentSizeBytes = record.RecalledAt is not null ? 0L : record.AttachmentSizeBytes,
            AttachmentWidth = record.RecalledAt is not null ? 0 : record.AttachmentWidth,
            AttachmentHeight = record.RecalledAt is not null ? 0 : record.AttachmentHeight,
            ExpiresAtUnixMs = record.ExpiresAt?.ToUnixTimeMilliseconds() ?? 0L,
            SenderErased = record.SenderErased,
            Reactions = record.RecalledAt is not null ? [] : ToWireReactions(record.Reactions),
            Polls = record.RecalledAt is not null || record.Poll is not { } poll ? [] : [ToWirePoll(poll)],
        };
    }

    public static PollWire ToWirePoll(PollRecord poll)
    {
        string[] options = new string[poll.Options.Count];
        int[] counts = new int[poll.Counts.Count];
        for (int i = 0; i < options.Length; i++)
        {
            options[i] = poll.Options[i];
        }

        for (int i = 0; i < counts.Length; i++)
        {
            counts[i] = poll.Counts[i];
        }

        return new PollWire
        {
            Options = options,
            Counts = counts,
            VoterCount = poll.VoterCount,
            Multiple = poll.Multiple,
            Anonymous = poll.Anonymous,
            ClosesAtUnixMs = poll.ClosesAt?.ToUnixTimeMilliseconds() ?? 0L,
            ClosedAtUnixMs = poll.ClosedAt?.ToUnixTimeMilliseconds() ?? 0L,
            Version = poll.Version,
            ViewerMask = poll.HasViewerMask ? poll.ViewerMask : 0,
            HasViewerMask = poll.HasViewerMask,
        };
    }

    public static MessageWire[] ToWireMessageList(MessageRecord? record)
        => record is null ? [] : [ToWireMessage(record)];

    public static PollWire[] ToWirePollList(PollRecord? poll)
        => poll is null ? [] : [ToWirePoll(poll)];

    /// <summary>Splits polls into the parallel arrays of a reply.</summary>
    public static (Guid[] MessageIds, PollWire[] Polls) ToWirePollAnswers(IReadOnlyList<(MessageId MessageId, PollRecord Poll)> answers)
    {
        Guid[] messageIds = new Guid[answers.Count];
        PollWire[] polls = new PollWire[answers.Count];
        for (int i = 0; i < answers.Count; i++)
        {
            messageIds[i] = answers[i].MessageId.Value;
            polls[i] = ToWirePoll(answers[i].Poll);
        }

        return (messageIds, polls);
    }

    private static ReactionWire[] ToWireReactions(IReadOnlyList<MessageReactionSummary> reactions)
    {
        if (reactions.Count == 0)
        {
            return [];
        }

        ReactionWire[] wires = new ReactionWire[reactions.Count];
        for (int i = 0; i < reactions.Count; i++)
        {
            MessageReactionSummary chip = reactions[i];
            Guid[] reactorIds = chip.ReactorIds.Count == 0 ? [] : new Guid[chip.ReactorIds.Count];
            for (int j = 0; j < reactorIds.Length; j++)
            {
                reactorIds[j] = chip.ReactorIds[j].Value;
            }

            wires[i] = new ReactionWire
            {
                Emoji = chip.Emoji,
                Count = chip.Count,
                ReactedByMe = chip.ReactedByMe,
                ReactorIds = reactorIds,
            };
        }

        return wires;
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

    public static OverseeRoomWire[] ToWireOverseeRooms(IReadOnlyList<OverseeRoomRecord> rooms)
    {
        if (rooms.Count == 0)
        {
            return [];
        }

        OverseeRoomWire[] wires = new OverseeRoomWire[rooms.Count];
        for (int i = 0; i < rooms.Count; i++)
        {
            OverseeRoomRecord room = rooms[i];
            wires[i] = new OverseeRoomWire
            {
                RoomId = room.RoomId.Value,
                Kind = room.Kind,
                Name = room.Name,
                Topic = room.Topic,
                LastSeq = room.LastSeq,
                MemberCount = room.MemberCount,
                IsDeleted = room.IsDeleted,
            };
        }

        return wires;
    }

    public static ConversationLabelWire ToWireLabel(ConversationLabelRecord record)
    {
        Guid[] roomIds = record.RoomIds.Count == 0 ? [] : new Guid[record.RoomIds.Count];
        for (int i = 0; i < record.RoomIds.Count; i++)
        {
            roomIds[i] = record.RoomIds[i].Value;
        }

        return new ConversationLabelWire
        {
            LabelId = record.Id.Value,
            Name = record.Name,
            ColorIndex = record.ColorIndex,
            SortOrder = record.SortOrder,
            RoomIds = roomIds,
        };
    }

    public static ConversationLabelWire[] ToWireLabels(IReadOnlyList<ConversationLabelRecord> labels)
    {
        if (labels.Count == 0)
        {
            return [];
        }

        ConversationLabelWire[] wires = new ConversationLabelWire[labels.Count];
        for (int i = 0; i < labels.Count; i++)
        {
            wires[i] = ToWireLabel(labels[i]);
        }

        return wires;
    }

    public static RoomMemberWire[] ToWireRoomMembers(IReadOnlyList<RoomMemberSummaryRecord> members)
    {
        if (members.Count == 0)
        {
            return [];
        }

        RoomMemberWire[] wires = new RoomMemberWire[members.Count];
        for (int i = 0; i < members.Count; i++)
        {
            RoomMemberSummaryRecord m = members[i];
            wires[i] = new RoomMemberWire
            {
                MemberId = m.MemberId.Value,
                DisplayName = m.DisplayName,
                Role = m.Role,
                AvatarObjectId = m.AvatarObjectId?.Value ?? Guid.Empty,
            };
        }

        return wires;
    }

    public static AdministeredRoomWire[] ToWireAdministeredRooms(IReadOnlyList<AdministeredRoomRecord> rooms)
    {
        AdministeredRoomWire[] wires = new AdministeredRoomWire[rooms.Count];
        for (int i = 0; i < rooms.Count; i++)
        {
            AdministeredRoomRecord r = rooms[i];
            wires[i] = new AdministeredRoomWire
            {
                RoomId = r.RoomId.Value,
                Kind = r.Kind,
                Name = r.Name,
                MemberCount = r.MemberCount,
                OwnerCount = r.OwnerCount,
                OwnerNames = [.. r.OwnerNames],
                // A day, not an instant: when somebody spoke is not the administrator's business.
                LastActivityDayUnixMs = new DateTimeOffset(r.LastActivityAt.UtcDateTime.Date, TimeSpan.Zero).ToUnixTimeMilliseconds(),
                CreatedAtUnixMs = r.CreatedAt.ToUnixTimeMilliseconds(),
                IsClosed = r.IsClosed,
                IsManaged = r.IsManaged,
                HasLegalHold = r.HasLegalHold,
            };
        }

        return wires;
    }

    public static RoomBoardItemWire ToWireBoardItem(RoomBoardItemRecord item)
        => new()
        {
            ItemId = item.Id.Value,
            RoomId = item.RoomId.Value,
            AuthorMemberId = item.AuthorId.Value,
            AuthorName = item.AuthorName,
            Kind = item.Kind,
            Title = item.Title,
            Content = item.Content,
            DueAtUnixMs = item.DueAt?.ToUnixTimeMilliseconds() ?? 0L,
            IsPinned = item.IsPinned,
            UpdatedAtUnixMs = item.UpdatedAt.ToUnixTimeMilliseconds(),
        };

    public static RoomBoardItemWire[] ToWireBoardItems(IReadOnlyList<RoomBoardItemRecord> items)
    {
        if (items.Count == 0)
        {
            return [];
        }

        RoomBoardItemWire[] wires = new RoomBoardItemWire[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            wires[i] = ToWireBoardItem(items[i]);
        }

        return wires;
    }

    public static FriendContactWire[] ToWireFriends(IReadOnlyList<FriendContactRecord> friends)
    {
        if (friends.Count == 0)
        {
            return [];
        }

        FriendContactWire[] wires = new FriendContactWire[friends.Count];
        for (int i = 0; i < friends.Count; i++)
        {
            FriendContactRecord f = friends[i];
            wires[i] = new FriendContactWire
            {
                MemberId = f.MemberId.Value,
                DisplayName = f.DisplayName,
                Email = f.Email,
                AvatarObjectId = f.AvatarObjectId?.Value ?? Guid.Empty,
            };
        }

        return wires;
    }

    public static FriendRequestWire[] ToWireFriendRequests(IReadOnlyList<FriendRequestRecord> requests)
    {
        if (requests.Count == 0)
        {
            return [];
        }

        FriendRequestWire[] wires = new FriendRequestWire[requests.Count];
        for (int i = 0; i < requests.Count; i++)
        {
            FriendRequestRecord r = requests[i];
            wires[i] = new FriendRequestWire
            {
                RequestId = r.Id.Value,
                PeerMemberId = r.PeerMemberId.Value,
                PeerDisplayName = r.PeerDisplayName,
                PeerEmail = r.PeerEmail,
                PeerAvatarObjectId = r.PeerAvatarObjectId?.Value ?? Guid.Empty,
                Greeting = r.Greeting,
                Source = FriendRequestSourceNames.Parse(r.Source),
                CreatedAtUnixMs = r.CreatedAt.ToUnixTimeMilliseconds(),
            };
        }

        return wires;
    }

    public static RoomInvitationWire[] ToWireRoomInvitations(IReadOnlyList<RoomInvitationRecord> invitations)
    {
        if (invitations.Count == 0)
        {
            return [];
        }

        RoomInvitationWire[] wires = new RoomInvitationWire[invitations.Count];
        for (int i = 0; i < invitations.Count; i++)
        {
            RoomInvitationRecord inv = invitations[i];
            wires[i] = new RoomInvitationWire
            {
                InvitationId = inv.Id.Value,
                RoomId = inv.RoomId.Value,
                RoomName = inv.RoomName,
                MemberCount = inv.MemberCount,
                InviterMemberId = inv.InviterId.Value,
                InviterDisplayName = inv.InviterDisplayName,
                CreatedAtUnixMs = inv.CreatedAt.ToUnixTimeMilliseconds(),
            };
        }

        return wires;
    }
}
