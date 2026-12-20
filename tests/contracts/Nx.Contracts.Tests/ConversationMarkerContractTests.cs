// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Contracts.Omnichannel.S2C;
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
