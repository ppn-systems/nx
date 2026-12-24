// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Accounts.C2S;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionChannelAccountManagerTests
{
    [Fact]
    public void PopulateSetChannelAccountManager_RoundTripsBothIds()
    {
        Assert.Equal(OmnichannelOpCode.SetChannelAccountManager, SetChannelAccountManager.StaticOpCode);

        Guid account = Guid.CreateVersion7();
        Guid manager = Guid.CreateVersion7();
        using SetChannelAccountManager request = new();

        ChannelAccountSocketClient.PopulateSetChannelAccountManager(request, account, manager);
        using SetChannelAccountManager copy = SetChannelAccountManager.Deserialize(request.Serialize());

        Assert.Equal(account, copy.ChannelAccountId);
        Assert.Equal(manager, copy.ManagerMemberId);
    }

    [Fact]
    public void CopyChannelAccount_ManagerMemberId_IsMapped()
    {
        Guid manager = Guid.CreateVersion7();
        ChannelAccountWire wire = new()
        {
            ChannelAccountId = Guid.CreateVersion7(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            ManagerMemberId = manager,
        };

        Assert.Equal(manager, ChannelAccountSocketClient.CopyChannelAccount(wire).ManagerMemberId);
    }

    [Fact]
    public void CopyChannelAccount_NoManager_IsEmptyGuid()
    {
        ChannelAccountWire wire = new()
        {
            ChannelAccountId = Guid.CreateVersion7(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
        };

        Assert.Equal(Guid.Empty, ChannelAccountSocketClient.CopyChannelAccount(wire).ManagerMemberId);
    }

    [Fact]
    public void CopyChannelAccount_HealthFields_AreMapped()
    {
        ChannelAccountWire wire = new()
        {
            ChannelAccountId = Guid.CreateVersion7(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            DownSinceUnixMs = 1_798_000_000_000,
            IsUnserved = true,
        };

        ChannelAccountSnapshot copy = ChannelAccountSocketClient.CopyChannelAccount(wire);

        Assert.Equal(1_798_000_000_000, copy.DownSinceUnixMs);
        Assert.True(copy.IsUnserved);
    }
}
