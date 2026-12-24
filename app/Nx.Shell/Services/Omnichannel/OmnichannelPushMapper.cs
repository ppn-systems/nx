// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Contacts;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>Maps pushed omnichannel messages and conversations; it never raises an event.</summary>
internal sealed class OmnichannelPushMapper(
    ChannelRoomStore channelRooms,
    ChannelAccountRegistry channelAccounts,
    MemberDirectoryService memberDirectory,
    LocalizationService loc,
    IWorkspaceSessionState state)
{
    /// <summary>The room a conversation push produced and whether its tag list changed.</summary>
    internal readonly record struct ConversationPushResult(ConversationRoomItem Room, bool TagsChanged);

    /// <summary>Maps a pushed message; returns false while its conversation is unknown.</summary>
    public bool TryMapMessage(ChannelMessageSnapshot push, [NotNullWhen(true)] out ChatMessageItem? item)
    {
        if (!channelRooms.TryGet(push.ConversationId, out ConversationRoomItem? room))
        {
            // The conversation event that follows adds the room, and counts what is noted here.
            if (OmnichannelModelMapper.IsFromCustomer(push))
            {
                _ = channelRooms.NoteCustomerMessage(push.ConversationId, push.Seq);
            }

            item = null;
            return false;
        }

        IReadOnlyDictionary<Guid, string> names = memberDirectory.CachedNames();
        item = OmnichannelModelMapper.MapMessage(push, room, state.Account.MemberId, state.Account.DisplayName, names, loc);
        if (item.RaisesUnread(room.Section) && channelRooms.NoteCustomerMessage(room.RoomId, item.RoomSeq) && item.RoomSeq > room.LastReadSeq)
        {
            ConversationRoomItem counted = room with { UnreadCount = room.UnreadCount + 1 };
            channelRooms.SetPushed(counted);
            _ = channelRooms.PersistAsync(counted);
        }

        return true;
    }

    /// <summary>Merges a pushed conversation into the room store; the caller persists it and raises the events.</summary>
    public ConversationPushResult MapConversation(ConversationSnapshot push)
    {
        IReadOnlyDictionary<Guid, string> names = memberDirectory.CachedNames();

        // The server zeroes LastReadSeq/UnreadCount on group pushes: read state stays local.
        ConversationRoomItem mapped = OmnichannelModelMapper.MapConversation(push, names, loc, channelAccounts.IsSendUnavailable(push.ChannelAccountId));
        ConversationRoomItem room;
        if (channelRooms.TryGet(push.ConversationId, out ConversationRoomItem? existing))
        {
            room = mapped with
            {
                LastReadSeq = existing.LastReadSeq,
                UnreadCount = existing.UnreadCount,
                CustomerHandle = existing.CustomerHandle,
                ChannelTagIds = push.TagIds.Count > 0 ? mapped.ChannelTagIds : existing.ChannelTagIds,
                // A refusal holds until a customer message moves the deadline.
                IsReplyRefusedAsLate = existing.IsReplyRefusedAsLate && mapped.ReplyDeadlineUtc == existing.ReplyDeadlineUtc,
            };
        }
        else
        {
            if (IsCustomerWaiting(push))
            {
                _ = channelRooms.NoteCustomerMessage(push.ConversationId, push.LastSeq);
            }

            room = mapped with { LastReadSeq = 0, UnreadCount = Math.Max(push.UnreadCount, channelRooms.CountedMessages(push.ConversationId)) };
        }

        bool tagsChanged = !channelRooms.TryGet(room.RoomId, out ConversationRoomItem? before)
            ? room.ChannelTagIds.Count > 0
            : !before.ChannelTagIds.SequenceEqual(room.ChannelTagIds);
        channelRooms.SetPushed(room);
        return new ConversationPushResult(room, tagsChanged);
    }

    // The snapshot names no author. Where the platform has a reply window, a window that opened with the last message
    // says that the customer wrote it; elsewhere the snapshot says nothing.
    private static bool IsCustomerWaiting(ConversationSnapshot push)
        => ChannelCapabilitiesTable.For(push.Channel).ReplyWindow is TimeSpan window
            && push.LastMessageAtUnixMs > 0
            && push.ReplyDeadlineAtUnixMs - (long)window.TotalMilliseconds == push.LastMessageAtUnixMs;
}
