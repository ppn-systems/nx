// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Contacts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;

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

    /// <summary>Maps a pushed message; while its conversation is unknown it is kept and false is returned.</summary>
    public bool TryMapMessage(ChannelMessageSnapshot push, [NotNullWhen(true)] out ChatMessageItem? item)
    {
        // The conversation event that follows adds the room, counts what is noted here and releases the message.
        // A message whose file an administrator removed is an old one that changed: never counted as new.
        bool counts = OmnichannelModelMapper.IsFromCustomer(push) && push.RemovedFile == RemovedFileKind.None;
        if (!channelRooms.TryGetOrHold(push, counts, out ConversationRoomItem? room))
        {
            item = null;
            return false;
        }

        IReadOnlyDictionary<Guid, string> names = memberDirectory.CachedNames();
        item = OmnichannelModelMapper.MapMessage(push, room, state.Account.MemberId, state.Account.DisplayName, names, loc);
        if (counts && item.RaisesUnread(room.Section) && channelRooms.NoteCustomerMessage(room.RoomId, item.RoomSeq) is { } counted)
        {
            _ = channelRooms.PersistAsync(counted);
        }

        return true;
    }

    /// <summary>Merges a pushed conversation into the room store; the caller persists it and raises the events.</summary>
    public ConversationPushResult MapConversation(ConversationSnapshot push)
    {
        IReadOnlyDictionary<Guid, string> names = memberDirectory.CachedNames();

        // The server zeroes LastReadSeq/UnreadCount on group pushes: read state stays local, and the store counts.
        ConversationRoomItem mapped = OmnichannelModelMapper.MapConversation(push, names, loc, channelAccounts.IsSendUnavailable(push.ChannelAccountId));
        bool tagsChanged = false;
        ConversationRoomItem room = channelRooms.Push(
            push.ConversationId,
            existing =>
            {
                ConversationRoomItem next = existing is null
                    ? mapped
                    : mapped with
                    {
                        // A phone belongs to the contact: after a merge the one held is another customer's.
                        CustomerHandle = existing.ChannelContactId == mapped.ChannelContactId ? existing.CustomerHandle : string.Empty,
                        // A refusal holds until a customer message moves the deadline.
                        IsReplyRefusedAsLate = existing.IsReplyRefusedAsLate && mapped.ReplyDeadlineUtc == existing.ReplyDeadlineUtc,
                    };
                tagsChanged = existing is null ? next.ChannelTagIds.Count > 0 : !existing.ChannelTagIds.SequenceEqual(next.ChannelTagIds);
                return next;
            },
            IsCustomerWaiting(push) ? push.LastSeq : 0);
        return new ConversationPushResult(room, tagsChanged);
    }

    // The snapshot names no author. Where the platform has a reply window, a window that opened with the last message
    // says that the customer wrote it; elsewhere the snapshot says nothing.
    private static bool IsCustomerWaiting(ConversationSnapshot push)
        => ChannelCapabilitiesTable.For(push.Channel).ReplyWindow is TimeSpan window
            && push.LastMessageAtUnixMs > 0
            && push.ReplyDeadlineAtUnixMs - (long)window.TotalMilliseconds == push.LastMessageAtUnixMs;
}
