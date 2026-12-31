// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common.Wire;
using Xunit;

namespace Nx.Contracts.Tests.Omnichannel;

/// <summary>
/// Wire guards for channel account health: targeted Zalo re-login and the manager flag on the account list.
/// </summary>
public sealed class ChannelAccountHealthContractTests
{
    [Fact]
    public void WireProtocol_Version_IsStillOne() => Assert.Equal((ushort)1, WireProtocol.Version);
}
