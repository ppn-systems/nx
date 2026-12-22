// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class ConversationMarkerContractTests
{
    [Fact]
    public void SetConversationMarker_RoundTripsAllFields()
    {
        Guid id = Guid.CreateVersion7();
        using SetConversationMarker packet = new()
        {
            ConversationId = id,
            Kind = ConversationMarkerKind.Mute,
            Enabled = true,
            MuteUntilUnixMs = 1_800_000_000_123,
        };

        using SetConversationMarker copy = SetConversationMarker.Deserialize(packet.Serialize());

        Assert.Equal(id, copy.ConversationId);
        Assert.Equal(ConversationMarkerKind.Mute, copy.Kind);
        Assert.True(copy.Enabled);
        Assert.Equal(1_800_000_000_123L, copy.MuteUntilUnixMs);
    }

    [Fact]
    public void ConversationMarkerChangedEvent_RoundTripsAllFields()
    {
        Guid id = Guid.CreateVersion7();
        using ConversationMarkerChangedEvent packet = new()
        {
            ConversationId = id,
            Pinned = true,
            MutedUntilUnixMs = -1,
            ManualUnread = true,
        };

        using ConversationMarkerChangedEvent copy = ConversationMarkerChangedEvent.Deserialize(packet.Serialize());

        Assert.Equal(id, copy.ConversationId);
        Assert.True(copy.Pinned);
        Assert.Equal(-1L, copy.MutedUntilUnixMs);
        Assert.True(copy.ManualUnread);
    }

    [Fact]
    public void ConversationWire_Markers_RoundTripAndDefaultToNone()
    {
        ConversationWire none = new();
        Assert.False(none.Pinned);
        Assert.Equal(0L, none.MutedUntilUnixMs);
        Assert.False(none.ManualUnread);

        using SyncConversationsReply packet = new()
        {
            Conversations = [new ConversationWire { Pinned = true, MutedUntilUnixMs = -1, ManualUnread = true }, new ConversationWire()],
        };

        using SyncConversationsReply copy = SyncConversationsReply.Deserialize(packet.Serialize());

        Assert.Equal(2, copy.Conversations.Length);
        Assert.True(copy.Conversations[0].Pinned);
        Assert.Equal(-1L, copy.Conversations[0].MutedUntilUnixMs);
        Assert.True(copy.Conversations[0].ManualUnread);
        Assert.False(copy.Conversations[1].Pinned);
        Assert.Equal(0L, copy.Conversations[1].MutedUntilUnixMs);
        Assert.False(copy.Conversations[1].ManualUnread);
    }

    [Fact]
    public void Opcodes_AreUniqueAndInOmnichannelRange()
    {
        ushort[] codes = [OmnichannelOpCode.SetConversationMarker, OmnichannelOpCode.ConversationMarkerChangedEvent];

        Assert.Equal(new ushort[] { 0x4019, 0x4809 }, codes);

        Assert.Equal(OmnichannelOpCode.SetConversationMarker, SetConversationMarker.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.ConversationMarkerChangedEvent, ConversationMarkerChangedEvent.StaticOpCode);
        Assert.All(codes, static c => Assert.InRange(c, (ushort)0x4000, (ushort)0x4FFF));
        Assert.Equal(codes.Length, codes.Distinct().Count());
    }

    [Fact]
    public void MarkerKind_ValuesAreThePersistedNumbers()
    {
        Assert.Equal(1, (int)ConversationMarkerKind.Pin);
        Assert.Equal(2, (int)ConversationMarkerKind.Mute);
        Assert.Equal(3, (int)ConversationMarkerKind.ManualUnread);
    }
}
