// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Accounts.S2C;
using Nx.Contracts.Omnichannel.Linking;
using Nx.Contracts.Omnichannel.Linking.C2S;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>
/// Wire guards for channel account health: targeted Zalo re-login and the manager flag on the account list.
/// </summary>
public sealed class ChannelAccountHealthContractTests
{
    [Fact]
    public void StartQrLogin_ChannelAccountIdAndKind_RoundTrips()
    {
        Guid id = Guid.Parse("01930000-0000-7000-8000-0000000000a1");
        using StartQrLogin packet = new() { ChannelAccountId = id, Kind = ChannelKind.ZaloPersonal };
        using StartQrLogin copy = StartQrLogin.Deserialize(packet.Serialize());
        Assert.Equal(id, copy.ChannelAccountId);
        Assert.Equal(ChannelKind.ZaloPersonal, copy.Kind);
    }

    [Fact]
    public void ListChannelAccountsReply_CallerCanManage_RoundTrips()
    {
        using ListChannelAccountsReply reply = new()
        {
            Status = OpStatus.Ok,
            CallerCanManage = true,
            Accounts =
            [
                new ChannelAccountWire
                {
                    ChannelAccountId = Guid.Parse("01930000-0000-7000-8000-0000000000a2"),
                    Kind = ChannelKind.ZaloPersonal,
                    DisplayName = "Account",
                    State = ChannelAccountState.NeedsRelogin,
                },
            ],
        };

        using ListChannelAccountsReply copy = ListChannelAccountsReply.Deserialize(reply.Serialize());
        Assert.Equal(OpStatus.Ok, copy.Status);
        Assert.True(copy.CallerCanManage);
        ChannelAccountWire only = Assert.Single(copy.Accounts);
        Assert.Equal(ChannelAccountState.NeedsRelogin, only.State);
    }

    [Fact]
    public void QrLoginStatus_AccountMismatch_IsNine()
    {
        Assert.Equal((byte)9, (byte)QrLoginStatus.AccountMismatch);
        string[] names =
        [
            "Starting", "Pending", "Scanned", "Connected", "Expired", "Declined", "Failed", "NotFound", "Cancelled",
        ];
        for (int i = 0; i < names.Length; i++)
        {
            Assert.Equal(names[i], ((QrLoginStatus)i).ToString());
        }
    }

    [Fact]
    public void WireProtocol_Version_IsStillOne() => Assert.Equal((ushort)1, WireProtocol.Version);
}
