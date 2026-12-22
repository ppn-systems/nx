// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Contracts.Common;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class ChatPresenceContractTests
{
    [Fact]
    public void SetTyping_RoundTrips_RoomIdAndFlag()
    {
        Guid roomId = Guid.NewGuid();
        using SetTyping source = new() { RoomId = roomId, IsTyping = true };

        using SetTyping copy = SetTyping.Deserialize(source.Serialize());

        Assert.Equal(roomId, copy.RoomId);
        Assert.True(copy.IsTyping);
    }

    [Fact]
    public void GetRoomReadStatesReply_RoundTrips_ParallelArraysAndFlags()
    {
        Guid roomId = Guid.NewGuid();
        Guid a = Guid.NewGuid();
        Guid b = Guid.NewGuid();
        using GetRoomReadStatesReply source = new()
        {
            Status = OpStatus.Ok,
            RoomId = roomId,
            ReceiptsEnabled = true,
            IsAggregate = false,
            MemberIds = [a, b],
            ReadSeqs = [7L, 9L],
        };

        using GetRoomReadStatesReply copy = GetRoomReadStatesReply.Deserialize(source.Serialize());

        Assert.Equal(OpStatus.Ok, copy.Status);
        Assert.Equal(roomId, copy.RoomId);
        Assert.True(copy.ReceiptsEnabled);
        Assert.False(copy.IsAggregate);
        Assert.Equal([a, b], copy.MemberIds);
        Assert.Equal([7L, 9L], copy.ReadSeqs);
    }

    [Fact]
    public void RoomTypingEvent_RoundTrips_AllFields()
    {
        Guid roomId = Guid.NewGuid();
        Guid memberId = Guid.NewGuid();
        using RoomTypingEvent source = new() { RoomId = roomId, MemberId = memberId, IsTyping = true };

        using RoomTypingEvent copy = RoomTypingEvent.Deserialize(source.Serialize());

        Assert.Equal(roomId, copy.RoomId);
        Assert.Equal(memberId, copy.MemberId);
        Assert.True(copy.IsTyping);
    }

    [Fact]
    public void RoomReadReceiptEvent_RoundTrips_AllFields()
    {
        Guid roomId = Guid.NewGuid();
        Guid memberId = Guid.NewGuid();
        using RoomReadReceiptEvent source = new() { RoomId = roomId, MemberId = memberId, LastReadSeq = 42 };

        using RoomReadReceiptEvent copy = RoomReadReceiptEvent.Deserialize(source.Serialize());

        Assert.Equal(roomId, copy.RoomId);
        Assert.Equal(memberId, copy.MemberId);
        Assert.Equal(42L, copy.LastReadSeq);
    }

    [Fact]
    public void PresenceOpcodes_AreExactlyTheDeclaredValues()
    {
        Assert.Equal((ushort)0x2080, ChatOpCode.SetTyping);
        Assert.Equal((ushort)0x2082, ChatOpCode.GetRoomReadStates);
        Assert.Equal((ushort)0x2083, ChatOpCode.GetRoomReadStatesReply);
        Assert.Equal((ushort)0x2804, ChatOpCode.RoomTypingEvent);
        Assert.Equal((ushort)0x2805, ChatOpCode.RoomReadReceiptEvent);

        List<(string Name, ushort Value)> all =
        [
            .. typeof(ChatOpCode)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(static f => f.FieldType == typeof(ushort))
                .Select(static f => (f.Name, (ushort)f.GetValue(null)!)),
        ];

        Assert.Equal(all.Count, all.Select(static x => x.Value).Distinct().Count());
    }
}
