// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Connector.Zalo.Outbound;
using Nx.Contracts.Omnichannel.Messages;
using Xunit;
using Zalo.Net.Endpoints;

namespace Nx.Connector.Zalo.Tests;

/// <summary>Pins the mapping of the six contract reactions to the Zalo reaction types.</summary>
public sealed class ZaloReactionMapTests
{
    [Theory]
    [InlineData(Reaction.Like, ZaloReactionType.Like)]
    [InlineData(Reaction.Heart, ZaloReactionType.Heart)]
    [InlineData(Reaction.Haha, ZaloReactionType.Haha)]
    [InlineData(Reaction.Wow, ZaloReactionType.Wow)]
    [InlineData(Reaction.Cry, ZaloReactionType.Cry)]
    [InlineData(Reaction.Angry, ZaloReactionType.Angry)]
    public void TryMap_SixKinds_MapToSameNamedZaloType(Reaction reaction, ZaloReactionType expected)
        => Assert.Equal(expected, ZaloReactionMap.TryMap(reaction));

    [Fact]
    public void TryMap_None_ReturnsNull()
        => Assert.Null(ZaloReactionMap.TryMap(Reaction.None));

    [Fact]
    public void TryMap_Undefined_ReturnsNull()
        => Assert.Null(ZaloReactionMap.TryMap((Reaction)200));
}
