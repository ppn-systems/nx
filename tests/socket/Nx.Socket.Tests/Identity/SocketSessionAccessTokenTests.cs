// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Linking.C2S;
using Nx.Socket.Omnichannel.Accounts;
using Xunit;

namespace Nx.Socket.Tests.Identity;

public sealed class SocketSessionAccessTokenTests
{
    [Fact]
    public void PopulateConnectAccessTokenAccount_CarriesAllFieldsThroughTheWire()
    {
        Guid id = Guid.CreateVersion7();
        using ConnectAccessTokenAccount request = new();
        ChannelAccountSocketClient.PopulateConnectAccessTokenAccount(request, ChannelKind.FacebookPage, id, "123456789", "Shop", "EAAFAKE.token");

        using ConnectAccessTokenAccount copy = ConnectAccessTokenAccount.Deserialize(request.Serialize());

        Assert.Equal(ChannelKind.FacebookPage, copy.Kind);
        Assert.Equal(id, copy.ChannelAccountId);
        Assert.Equal("123456789", copy.ExternalAccountId);
        Assert.Equal("Shop", copy.DisplayName);
        Assert.Equal("EAAFAKE.token", copy.AccessToken);
    }
}
