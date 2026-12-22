// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Contracts.Omnichannel.FriendRequests.C2S;
using Nx.Contracts.Omnichannel.FriendRequests.S2C;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class ChannelFriendRequestContractTests
{
    [Fact]
    public void Opcodes_AreExactlyTheFriendRequestRange_AndUnique()
    {
        ushort[] codes =
        [
            OmnichannelOpCode.FindChannelFriendByPhone,
            OmnichannelOpCode.ChannelFriendRequestStartedReply,
            OmnichannelOpCode.SendChannelFriendRequest,
            OmnichannelOpCode.UndoChannelFriendRequest,
            OmnichannelOpCode.GetChannelFriendRequest,
            OmnichannelOpCode.GetChannelFriendRequestReply,
        ];

        Assert.Equal(new ushort[] { 0x4070, 0x4071, 0x4072, 0x4073, 0x4074, 0x4075 }, codes);
        Assert.Equal(codes.Length, codes.Distinct().Count());
    }

    [Fact]
    public void StaticOpCodes_MatchTheConstants()
    {
        Assert.Equal(OmnichannelOpCode.FindChannelFriendByPhone, FindChannelFriendByPhone.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.SendChannelFriendRequest, SendChannelFriendRequest.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.UndoChannelFriendRequest, UndoChannelFriendRequest.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.GetChannelFriendRequest, GetChannelFriendRequest.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.ChannelFriendRequestStartedReply, ChannelFriendRequestStartedReply.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.GetChannelFriendRequestReply, GetChannelFriendRequestReply.StaticOpCode);
    }

    [Fact]
    public void EnumValues_AreTheDocumentedNumbers()
    {
        Assert.Equal(
            [1, 2, 3, 4, 5, 6, 7],
            [.. Enum.GetValues<ChannelFriendRequestStatus>().Select(static v => (int)v)]);
        Assert.Equal(
            [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10],
            [.. Enum.GetValues<ChannelFriendRequestRefusal>().Select(static v => (int)v)]);
        Assert.Equal(1, (int)ChannelFriendRequestStatus.Pending);
        Assert.Equal(6, (int)ChannelFriendRequestStatus.Blocked);
        Assert.Equal(1, (int)ChannelFriendRequestRefusal.KillSwitchOff);
        Assert.Equal(9, (int)ChannelFriendRequestRefusal.InvalidGreeting);
        Assert.Equal(7, (int)ChannelFriendRequestStatus.Withdrawn);
        Assert.Equal(10, (int)ChannelFriendRequestRefusal.UndoTargetMissing);
    }

    [Fact]
    public void UndoPacket_HasExactlyTheTwoIds_AndNoText()
    {
        PropertyInfo[] properties =
        [
            .. typeof(UndoChannelFriendRequest)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(static p => p.GetCustomAttribute<Nalix.Abstractions.Serialization.SerializeOrderAttribute>() is not null),
        ];

        Assert.Equal(["ChannelAccountId", "SendRequestId"], properties.Select(static p => p.Name).Order(StringComparer.Ordinal));
        Assert.All(properties, static p => Assert.Equal(typeof(Guid), p.PropertyType));
    }

    [Theory]
    [InlineData(typeof(ChannelFriendRequestStartedReply))]
    [InlineData(typeof(GetChannelFriendRequestReply))]
    public void Replies_ExposeNoPhoneGreetingOrProviderId(Type reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        string[] forbidden = ["Phone", "Greeting", "ProviderUserId", "Uid"];
        foreach (PropertyInfo property in reply.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            Assert.DoesNotContain(property.Name, forbidden);
        }
    }

    [Fact]
    public void C2SPackets_RoundTrip()
    {
        Guid account = Guid.NewGuid();
        Guid lookup = Guid.NewGuid();

        using FindChannelFriendByPhone find = new() { ChannelAccountId = account, Phone = "+84 912 345 678" };
        using FindChannelFriendByPhone findCopy = FindChannelFriendByPhone.Deserialize(find.Serialize());
        Assert.Equal(account, findCopy.ChannelAccountId);
        Assert.Equal("+84 912 345 678", findCopy.Phone);

        using SendChannelFriendRequest send = new() { ChannelAccountId = account, LookupRequestId = lookup, Greeting = "Xin chao" };
        using SendChannelFriendRequest sendCopy = SendChannelFriendRequest.Deserialize(send.Serialize());
        Assert.Equal(account, sendCopy.ChannelAccountId);
        Assert.Equal(lookup, sendCopy.LookupRequestId);
        Assert.Equal("Xin chao", sendCopy.Greeting);

        using UndoChannelFriendRequest undo = new() { ChannelAccountId = account, SendRequestId = lookup };
        using UndoChannelFriendRequest undoCopy = UndoChannelFriendRequest.Deserialize(undo.Serialize());
        Assert.Equal(account, undoCopy.ChannelAccountId);
        Assert.Equal(lookup, undoCopy.SendRequestId);

        using GetChannelFriendRequest get = new() { RequestId = lookup };
        using GetChannelFriendRequest getCopy = GetChannelFriendRequest.Deserialize(get.Serialize());
        Assert.Equal(lookup, getCopy.RequestId);
    }

    [Fact]
    public void Validators_RejectOversizedText()
    {
        using FindChannelFriendByPhone find = new() { Phone = new string('1', FindChannelFriendByPhone.MaxPhone) };
        Assert.True(find.Validate(out _));
        find.Phone = new string('1', FindChannelFriendByPhone.MaxPhone + 1);
        Assert.False(find.Validate(out string? reason));
        Assert.NotNull(reason);

        using SendChannelFriendRequest send = new() { Greeting = new string('x', SendChannelFriendRequest.MaxGreeting) };
        Assert.True(send.Validate(out _));
        send.Greeting = new string('x', SendChannelFriendRequest.MaxGreeting + 1);
        Assert.False(send.Validate(out _));
        Assert.Equal(120 + WireBounds.TextSlack, SendChannelFriendRequest.MaxGreeting);
    }
}
