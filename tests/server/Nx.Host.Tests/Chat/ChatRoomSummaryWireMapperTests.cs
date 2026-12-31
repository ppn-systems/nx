// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Handlers.Internal;
using Xunit;

namespace Nx.Host.Tests.Chat;

/// <summary>What the room list reply says about the last message of a room.</summary>
public sealed class ChatRoomSummaryWireMapperTests
{
    [Fact]
    public void ToWireRoomSummaries_LongLastMessage_IsCutAndItsFactsAreCarried()
    {
        MemberId sender = MemberId.NewVersion7();
        DateTimeOffset at = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
        RoomSummaryRecord record = new()
        {
            RoomId = RoomId.NewVersion7(),
            Kind = RoomKind.PublicChannel,
            LastMessageSeq = 9,
            LastMessageSenderId = sender,
            IsLastMessageSenderErased = true,
            LastMessagePreview = new string('x', 400),
            PinnedMessagePreview = new string('p', 400),
            LastMessageAttachment = LastMessageAttachmentKind.File,
            LastActivityAt = at,
            LastMessageExpiresAt = at.AddDays(1),
        };

        RoomSummaryWire wire = Assert.Single(ChatWireMapper.ToWireRoomSummaries([record]));

        Assert.Equal(new string('x', RoomPreviewRules.MaxPreviewLength), wire.LastMessagePreview);
        Assert.Equal(new string('p', RoomPreviewRules.MaxPreviewLength), wire.PinnedMessagePreview);
        Assert.Equal(
            (9L, sender.Value, true, LastMessageAttachmentKind.File, false, at.ToUnixTimeMilliseconds()),
            (wire.LastMessageSeq, wire.LastMessageSenderId, wire.IsLastMessageSenderErased, wire.LastMessageAttachment, wire.IsLastMessageRecalled, wire.LastActivityAtUnixMs));
        Assert.Equal(at.AddDays(1).ToUnixTimeMilliseconds(), wire.LastMessageExpiresAtUnixMs);
    }
}
