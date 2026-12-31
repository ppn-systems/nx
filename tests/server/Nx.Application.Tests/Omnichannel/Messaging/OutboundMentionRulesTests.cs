// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Domain.Omnichannel.Messaging;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Messaging;

public sealed class OutboundMentionRulesTests
{
    [Fact]
    public void IsWellFormed_AcceptsASingleAtNameSpan()
        => Assert.True(OutboundMentionRules.IsWellFormed("@An xin chào", [new ChannelMention("u-1", 0, 3)]));

    [Fact]
    public void IsWellFormed_RejectsEmptyList()
        => Assert.False(OutboundMentionRules.IsWellFormed("@An xin chào", []));

    [Fact]
    public void IsWellFormed_RejectsMoreThanMax()
    {
        string body = string.Concat(System.Linq.Enumerable.Repeat("@a ", OutboundMentionRules.MaxPerMessage + 1));
        List<ChannelMention> atMax = [];
        for (int i = 0; i < OutboundMentionRules.MaxPerMessage; i++)
        {
            atMax.Add(new ChannelMention("u" + i, i * 3, 2));
        }

        Assert.True(OutboundMentionRules.IsWellFormed(body, atMax));
        atMax.Add(new ChannelMention("u-extra", OutboundMentionRules.MaxPerMessage * 3, 2));
        Assert.False(OutboundMentionRules.IsWellFormed(body, atMax));
    }

    [Fact]
    public void IsWellFormed_RejectsOffsetPastTheBody()
    {
        Assert.True(OutboundMentionRules.IsWellFormed("hi @An", [new ChannelMention("u-1", 3, 3)]));
        Assert.False(OutboundMentionRules.IsWellFormed("hi @An", [new ChannelMention("u-1", 3, 4)]));
        Assert.False(OutboundMentionRules.IsWellFormed("hi @An", [new ChannelMention("u-1", 6, 2)]));
        Assert.False(OutboundMentionRules.IsWellFormed("hi @An", [new ChannelMention("u-1", -1, 3)]));
    }

    [Fact]
    public void IsWellFormed_RejectsSpanNotStartingWithAt()
        => Assert.False(OutboundMentionRules.IsWellFormed("hi An there", [new ChannelMention("u-1", 3, 2)]));

    [Fact]
    public void IsWellFormed_RejectsLengthBelowTwo()
    {
        Assert.False(OutboundMentionRules.IsWellFormed("@ An", [new ChannelMention("u-1", 0, 1)]));
        Assert.False(OutboundMentionRules.IsWellFormed("@ An", [new ChannelMention("u-1", 0, 0)]));
    }

    [Fact]
    public void IsWellFormed_RejectsOverlappingSpans()
    {
        Assert.False(OutboundMentionRules.IsWellFormed("@An @Binh", [new ChannelMention("u-2", 4, 5), new ChannelMention("u-1", 0, 5)]));
        Assert.False(OutboundMentionRules.IsWellFormed("@An@Binh", [new ChannelMention("u-1", 0, 4), new ChannelMention("u-2", 3, 5)]));
        Assert.True(OutboundMentionRules.IsWellFormed("@An @Binh", [new ChannelMention("u-2", 4, 5), new ChannelMention("u-1", 0, 3)]));
    }

    [Fact]
    public void IsWellFormed_RejectsMinusOneAndWhitespaceIds()
    {
        foreach (string id in new[] { "-1", string.Empty, " ", "u 1", "u\t1", "u\n1", "u\u00011", new string('9', OutboundMentionRules.MaxProviderUserIdLength + 1) })
        {
            Assert.False(OutboundMentionRules.IsWellFormed("@An xin chào", [new ChannelMention(id, 0, 3)]), id);
        }

        Assert.True(OutboundMentionRules.IsWellFormed("@An xin chào", [new ChannelMention(new string('9', OutboundMentionRules.MaxProviderUserIdLength), 0, 3)]));
    }

    [Fact]
    public void IsWellFormed_RejectsIntegerOverflowOffsets()
    {
        Assert.False(OutboundMentionRules.IsWellFormed("@An", [new ChannelMention("u-1", int.MaxValue, 2)]));
        Assert.False(OutboundMentionRules.IsWellFormed("@An", [new ChannelMention("u-1", 1, int.MaxValue)]));
        Assert.False(OutboundMentionRules.IsWellFormed("@An @Bình", [new ChannelMention("u-1", 0, int.MaxValue), new ChannelMention("u-2", 4, 2)]));
    }

    [Fact]
    public void IsWellFormed_CountsVietnameseTextInUtf16Units()
    {
        // Precomposed and decomposed letters count as the UTF-16 units they are stored in; the span must match them exactly.
        string precomposed = "Chào @Nguyễn Văn";
        string decomposed = "Chào @Nguye\u0302\u0303n Văn";

        Assert.True(OutboundMentionRules.IsWellFormed(precomposed, [new ChannelMention("u-1", 5, 7)]));
        Assert.False(OutboundMentionRules.IsWellFormed(precomposed, [new ChannelMention("u-1", 5, 12)]));
        Assert.True(OutboundMentionRules.IsWellFormed(decomposed, [new ChannelMention("u-1", 5, 9)]));
        Assert.Equal(precomposed.Length + 2, decomposed.Length);
        Assert.True(OutboundMentionRules.IsWellFormed(decomposed, [new ChannelMention("u-1", 5, decomposed.Length - 5)]));
    }
}
