// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Messages.C2S;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>Wire guards for <c>HideMessageForMe</c>.</summary>
public sealed class HideMessageForMeContractTests
{
    [Fact]
    public void HideMessageForMe_OpCode_Is0x205C()
        => Assert.Equal((ushort)0x205C, HideMessageForMe.StaticOpCode);

    [Fact]
    public void HideMessageForMe_RoundTrips_RoomIdAndMessageId()
    {
        Guid roomId = Guid.Parse("01930000-0000-7000-8000-0000000000e1");
        Guid messageId = Guid.Parse("01930000-0000-7000-8000-0000000000e2");
        using HideMessageForMe packet = new() { RoomId = roomId, MessageId = messageId };
        using HideMessageForMe copy = HideMessageForMe.Deserialize(packet.Serialize());
        Assert.Equal(roomId, copy.RoomId);
        Assert.Equal(messageId, copy.MessageId);
    }
}
