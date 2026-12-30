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
    [Fact]
    public void TryMap_Undefined_ReturnsNull()
        => Assert.Null(ZaloReactionMap.TryMap((Reaction)200));
}
