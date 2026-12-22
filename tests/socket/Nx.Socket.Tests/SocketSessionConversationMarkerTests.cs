// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionConversationMarkerTests
{
    [Theory]
    [InlineData(ConversationMarkerKind.Pin, true, 0L)]
    [InlineData(ConversationMarkerKind.Mute, true, -1L)]
    [InlineData(ConversationMarkerKind.Mute, true, 1_800_000_000_000L)]
    [InlineData(ConversationMarkerKind.ManualUnread, false, 0L)]
    public void SetConversationMarker_Populate_RoundTrips(ConversationMarkerKind kind, bool enabled, long muteUntil)
    {
        Assert.Equal(OmnichannelOpCode.SetConversationMarker, SetConversationMarker.StaticOpCode);
        Assert.Equal(0x4019, SetConversationMarker.StaticOpCode);
        Guid conversationId = Guid.CreateVersion7();
        using SetConversationMarker req = new();
        ConversationSocketClient.PopulateSetConversationMarker(req, conversationId, kind, enabled, muteUntil);
        using SetConversationMarker copy = SetConversationMarker.Deserialize(req.Serialize());
        Assert.Equal(conversationId, copy.ConversationId);
        Assert.Equal(kind, copy.Kind);
        Assert.Equal(enabled, copy.Enabled);
        Assert.Equal(muteUntil, copy.MuteUntilUnixMs);
    }

    [Fact]
    public void ConversationMarkerChangedEvent_Copy_CarriesTheFullState()
    {
        Assert.Equal(0x4809, ConversationMarkerChangedEvent.StaticOpCode);
        Guid conversationId = Guid.CreateVersion7();
        using ConversationMarkerChangedEvent pkt = new()
        {
            ConversationId = conversationId,
            Pinned = true,
            MutedUntilUnixMs = -1,
            ManualUnread = true,
        };
        using ConversationMarkerChangedEvent roundTripped = ConversationMarkerChangedEvent.Deserialize(pkt.Serialize());
        ConversationMarkerSnapshot snapshot = ConversationSocketClient.CopyConversationMarker(roundTripped);
        Assert.Equal(new ConversationMarkerSnapshot(conversationId, true, -1, true), snapshot);
    }
}
