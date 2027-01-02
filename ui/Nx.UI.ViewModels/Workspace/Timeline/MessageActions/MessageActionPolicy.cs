// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;

namespace Nx.UI.ViewModels.Workspace.Timeline.MessageActions;

/// <summary>
/// Client-side mirror of the server's rules for the acts of a message, including channel recall driven by the capability table. It only decides which actions
/// are offered; the server stays authoritative and re-checks every request.
/// </summary>
internal static class MessageActionPolicy
{
    /// <summary>Author recall window; mirrors the server constant.</summary>
    public static readonly TimeSpan AuthorRecallWindow = TimeSpan.FromHours(24);

    /// <summary>
    /// True in a room the caller only oversees (D13): a message there offers only what reads, copies or stays on this
    /// device. Every act that writes into the room, or that the server refuses somebody who is not a member, asks here.
    /// </summary>
    public static bool IsReadOnly(ConversationRoomItem room) => room.IsOverseeReadOnly;

    /// <summary>
    /// False for a message with a file in a read-only room: the server takes a file only from a member of its room. A text
    /// goes on to another room as a message of its own, so it may.
    /// </summary>
    // The server hands the files of a room to its members; a copy the device already holds is still saved and opened.
    public static bool OffersFile(bool isReadOnly, bool isHeldOnDevice) => !isReadOnly || isHeldOnDevice;

    public static bool CanForward(ConversationRoomItem room, bool hasFile) => !IsReadOnly(room) || !hasFile;

    /// <summary>True when the caller may edit <paramref name="msg"/>: own, live, text-only message in a room the caller may post in.</summary>
    public static bool CanEdit(ConversationRoomItem room, ChatMessageItem msg)
        => !IsReadOnly(room)
            && room.ExternalChannel is null
            && RoomPostingRule.MayPost(room)
            && msg.IsMine
            && !msg.IsSystem
            && !msg.IsInternalNote
            && !msg.IsRecalled
            && msg.Attachment is null
            && msg.RemovedFile == RemovedFileKind.None
            && msg.Poll is null
            && msg.ChannelPoll is null;

    /// <summary>
    /// True when a reply may quote <paramref name="msg"/>. In a customer conversation the platform must carry quotes, the
    /// reply must not be a note, and the message must be one the platform already has: the server refuses every other.
    /// </summary>
    public static bool CanReply(ConversationRoomItem room, ChatMessageItem msg, bool isComposingNote)
        => !IsReadOnly(room)
            && RoomPostingRule.MayPost(room)
            && (room.ExternalChannel is not ChannelKind kind
                || (ChannelCapabilitiesTable.For(kind).Quotes
                    && !isComposingNote
                    && !msg.IsInternalNote
                    && !msg.IsRecalled
                    && msg.ChannelPoll is null
                    && !msg.IsAwaitingPlatform
                    && msg.DeliveryState is MessageDeliveryState.Sent or MessageDeliveryState.PartiallySent));

    /// <summary>
    /// True when the caller may recall <paramref name="msg"/>. Internal chat: author within the window, or a room moderator/owner.
    /// Channel rooms: the platform has recall in <see cref="ChannelCapabilitiesTable"/>, the message is a sent, live, Nx-sent
    /// outbound message inside the platform window, and the caller sent it or has the assign permission (the server rule).
    /// </summary>
    public static bool CanRecall(ConversationRoomItem room, ChatMessageItem msg, DateTimeOffset nowUtc, RecallAuthority authority)
    {
        if (IsReadOnly(room))
        {
            return false;
        }

        if (room.ExternalChannel is ChannelKind kind)
        {
            RecallCapability? recall = ChannelCapabilitiesTable.For(kind).Recall;
            return recall is not null
                && authority.CanHandle
                && GroupConversationPolicy.AllowsRecall(room)
                && !msg.IsRecalled
                && !msg.IsInternalNote
                && !msg.IsSystem
                && msg.DeliveryState == MessageDeliveryState.Sent
                && nowUtc - msg.CreatedAtUtc <= recall.Window
                && (msg.IsMine || (authority.CanAssign && msg.IsAgentSent));
        }

        if (msg.IsSystem || msg.IsInternalNote || msg.IsRecalled)
        {
            return false;
        }

        if (msg.IsMine && nowUtc - msg.CreatedAtUtc <= AuthorRecallWindow)
        {
            return true;
        }

        return room.Kind != ConversationKind.Direct
            && room.MyRole is RoomMemberRole.Moderator or RoomMemberRole.Owner;
    }
}
