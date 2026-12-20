// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Chat;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Timeline;

/// <summary>
/// Client-side mirror of the server edit/recall rules, including Zalo recall. It only decides which actions are offered;
/// the server stays authoritative and re-checks every request.
/// </summary>
internal static class MessageActionPolicy
{
    /// <summary>Author recall window; mirrors the server constant.</summary>
    public static readonly TimeSpan AuthorRecallWindow = TimeSpan.FromHours(24);

    /// <summary>Zalo agent recall window; mirrors the server's <c>OutboundRecallPolicy.ZaloRecallWindow</c> (the server stays authoritative).</summary>
    public static readonly TimeSpan ChannelRecallWindow = TimeSpan.FromHours(24);

    /// <summary>True when the caller may edit <paramref name="msg"/>: own, live, text-only message.</summary>
    public static bool CanEdit(ConversationRoomItem room, ChatMessageItem msg)
        => room.ExternalChannel == ExternalChannelKind.None
            && msg.IsMine
            && !msg.IsSystem
            && !msg.IsInternalNote
            && !msg.IsRecalled
            && msg.Attachment is null;

    /// <summary>True when the caller may recall <paramref name="msg"/>: author within the window, or a room moderator/owner.</summary>
    public static bool CanRecall(ConversationRoomItem room, ChatMessageItem msg, DateTimeOffset nowUtc, bool canRecallChannelMessage)
    {
        if (room.ExternalChannel != ExternalChannelKind.None)
        {
            return room.ExternalChannel == ExternalChannelKind.ZaloPersonal
                && canRecallChannelMessage
                && !room.IsOverseeReadOnly
                && msg.IsMine
                && !msg.IsRecalled
                && !msg.IsInternalNote
                && !msg.IsSystem
                && msg.DeliveryState == MessageDeliveryState.Sent
                && nowUtc - msg.CreatedAtUtc <= ChannelRecallWindow;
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
