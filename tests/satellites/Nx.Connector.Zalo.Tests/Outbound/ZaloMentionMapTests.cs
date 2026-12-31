// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using Nx.Connector.Zalo.Outbound;
using Nx.Domain.Omnichannel.Messaging;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests.Outbound;

/// <summary>Stored outbound mentions reach Zalo.Net unchanged: same unit (UTF-16 chars), never an @all.</summary>
public sealed class ZaloMentionMapTests
{
    [Fact]
    public void From_KeepsOrder()
    {
        IReadOnlyList<ZaloMention> mapped = ZaloMentionMap.From([new ChannelMention("u2", 9, 4), new ChannelMention("u1", 0, 3)]);

        Assert.Equal(["u2", "u1"], [.. mapped.Select(m => m.Uid)]);
    }

    [Fact]
    public void From_NeverSetsIsMentionAll()
    {
        IReadOnlyList<ZaloMention> mapped = ZaloMentionMap.From([new ChannelMention("u1", 0, 3), new ChannelMention("-1", 4, 4)]);

        Assert.All(mapped, m => Assert.False(m.IsMentionAll));
        Assert.Equal("-1", mapped[1].Uid);
    }
}
