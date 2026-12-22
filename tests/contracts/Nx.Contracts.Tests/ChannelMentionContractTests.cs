// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Messages.C2S;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class ChannelMentionContractTests
{
    [Fact]
    public void ChannelMentionWire_RoundTripsThroughTheFormatter()
    {
        using SendChannelMessage original = new()
        {
            ConversationId = Guid.CreateVersion7(),
            Body = "@An hi",
            Mentions = [new ChannelMentionWire { ProviderUserId = "u-1", Offset = 0, Length = 3 }],
        };

        using SendChannelMessage copy = SendChannelMessage.Deserialize(original.Serialize());

        ChannelMentionWire mention = Assert.Single(copy.Mentions);
        Assert.Equal("u-1", mention.ProviderUserId);
        Assert.Equal(0, mention.Offset);
        Assert.Equal(3, mention.Length);
    }

    [Fact]
    public void SendChannelMessage_Mentions_RoundTripsAndEmptyByDefault()
    {
        using SendChannelMessage empty = new();
        Assert.Empty(empty.Mentions);

        using SendChannelMessage copy = SendChannelMessage.Deserialize(empty.Serialize());
        Assert.Empty(copy.Mentions);

        using SendChannelMessage two = new()
        {
            Body = "@a @b",
            Mentions = [new ChannelMentionWire { ProviderUserId = "1", Offset = 0, Length = 2 }, new ChannelMentionWire { ProviderUserId = "2", Offset = 3, Length = 2 }],
        };
        using SendChannelMessage back = SendChannelMessage.Deserialize(two.Serialize());
        Assert.Equal(2, back.Mentions.Length);
        Assert.Equal("2", back.Mentions[1].ProviderUserId);
        Assert.Equal(3, back.Mentions[1].Offset);
    }

    [Fact]
    public void Validate_RejectsMoreThanMaxMentions()
    {
        using SendChannelMessage packet = new() { Mentions = Build(ChannelMentionWire.MaxPerMessage + 1) };

        Assert.False(packet.Validate(out string? reason));
        Assert.False(string.IsNullOrEmpty(reason));
    }

    [Fact]
    public void Validate_AcceptsExactlyMaxMentions()
    {
        using SendChannelMessage packet = new() { Mentions = Build(ChannelMentionWire.MaxPerMessage) };

        Assert.True(packet.Validate(out string? reason));
        Assert.Null(reason);
    }

    [Fact]
    public void Validate_RejectsAnOverlongProviderUserId()
    {
        using SendChannelMessage packet = new()
        {
            Mentions = [new ChannelMentionWire { ProviderUserId = new string('9', ChannelMentionWire.MaxProviderUserIdLength + 1), Offset = 0, Length = 2 }],
        };

        Assert.False(packet.Validate(out string? reason));
        Assert.False(string.IsNullOrEmpty(reason));
    }

    [Fact]
    public void Validate_RejectsANullElement()
    {
        using SendChannelMessage packet = new() { Mentions = [null!] };

        Assert.False(packet.Validate(out string? reason));
        Assert.False(string.IsNullOrEmpty(reason));
    }

    private static ChannelMentionWire[] Build(int count)
    {
        ChannelMentionWire[] items = new ChannelMentionWire[count];
        for (int i = 0; i < count; i++)
        {
            items[i] = new ChannelMentionWire { ProviderUserId = "u" + i, Offset = i * 3, Length = 2 };
        }

        return items;
    }
}
