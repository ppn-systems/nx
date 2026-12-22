// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Contracts.Omnichannel.FriendRequests.C2S;
using Nx.Contracts.Omnichannel.FriendRequests.S2C;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class ChannelFriendRequestContractTests
{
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
