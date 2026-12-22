// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Accounts.S2C;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionOmnichannelAccountTests
{
    [Fact]
    public void ListChannelAccountsReply_MapsAccountsAndCallerCanManage()
    {
        Guid id = Guid.CreateVersion7();
        using ListChannelAccountsReply reply = new()
        {
            Status = OpStatus.Ok,
            CallerCanManage = true,
            Accounts =
            [
                new ChannelAccountWire
                {
                    ChannelAccountId = id,
                    Kind = ChannelKind.ZaloPersonal,
                    DisplayName = "Shop",
                    State = ChannelAccountState.NeedsRelogin,
                    StateReason = "session_expired",
                    LastConnectedAtUnixMs = 42,
                },
            ],
        };
        using ListChannelAccountsReply copy = ListChannelAccountsReply.Deserialize(reply.Serialize());

        ListChannelAccountsOutcome outcome = new(copy.Status, ChannelAccountSocketClient.CopyChannelAccounts(copy.Accounts), copy.CallerCanManage);

        Assert.True(outcome.IsOk);
        Assert.True(outcome.CallerCanManage);
        ChannelAccountSnapshot row = Assert.Single(outcome.Accounts);
        Assert.Equal(new ChannelAccountSnapshot(id, ChannelKind.ZaloPersonal, "Shop", ChannelAccountState.NeedsRelogin, "session_expired", 42), row);
    }

    [Fact]
    public void CopyChannelAccounts_Null_IsEmpty()
    {
        Assert.Empty(ChannelAccountSocketClient.CopyChannelAccounts(null));
        Assert.Empty(ChannelAccountSocketClient.CopyChannelAccounts([]));
    }

    [Fact]
    public void ChannelAccountStatusChangedEvent_MapsEveryField()
    {
        Guid id = Guid.CreateVersion7();
        using ChannelAccountStatusChangedEvent evt = new()
        {
            Account = new ChannelAccountWire
            {
                ChannelAccountId = id,
                Kind = ChannelKind.ZaloPersonal,
                DisplayName = "Shop",
                State = ChannelAccountState.Degraded,
                StateReason = "r",
                LastConnectedAtUnixMs = 7,
            },
        };
        using ChannelAccountStatusChangedEvent copy = ChannelAccountStatusChangedEvent.Deserialize(evt.Serialize());

        ChannelAccountSnapshot mapped = ChannelAccountSocketClient.CopyChannelAccount(copy.Account);

        Assert.Equal(new ChannelAccountSnapshot(id, ChannelKind.ZaloPersonal, "Shop", ChannelAccountState.Degraded, "r", 7), mapped);
    }
}
