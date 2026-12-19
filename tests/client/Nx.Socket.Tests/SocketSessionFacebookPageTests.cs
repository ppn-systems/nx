// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Socket.Session;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionFacebookPageTests
{
    [Fact]
    public void ConnectFacebookPage_PacketUsesOpcode0x400CAndCarriesAllFieldsThroughTheWire()
    {
        Guid id = Guid.CreateVersion7();
        using ConnectFacebookPage request = new();
        SocketSession.PopulateConnectFacebookPage(request, id, "123456789", "Shop", "EAAFAKE.token");

        using ConnectFacebookPage copy = ConnectFacebookPage.Deserialize(request.Serialize());

        Assert.Equal(OmnichannelOpCode.ConnectFacebookPage, ConnectFacebookPage.StaticOpCode);
        Assert.Equal((ushort)0x400C, ConnectFacebookPage.StaticOpCode);
        Assert.Equal(id, copy.ChannelAccountId);
        Assert.Equal("123456789", copy.PageId);
        Assert.Equal("Shop", copy.DisplayName);
        Assert.Equal("EAAFAKE.token", copy.PageAccessToken);
    }

    [Fact]
    public void PopulateConnectFacebookPage_CopiesFields()
    {
        using ConnectFacebookPage request = new();

        SocketSession.PopulateConnectFacebookPage(request, Guid.Empty, "42", "Name", "tok");

        Assert.Equal(Guid.Empty, request.ChannelAccountId);
        Assert.Equal("42", request.PageId);
        Assert.Equal("Name", request.DisplayName);
        Assert.Equal("tok", request.PageAccessToken);
    }
}
