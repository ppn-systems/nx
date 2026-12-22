// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Accounts.C2S;
using Nx.Contracts.Omnichannel.Accounts.S2C;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>Wire guards for the channel account manager appointment (packet, wire field, audit values).</summary>
public sealed class ChannelAccountManagerContractTests
{
    [Fact]
    public void SetChannelAccountManager_RoundTrips()
    {
        Guid account = Guid.Parse("01930000-0000-7000-8000-0000000000b1");
        Guid manager = Guid.Parse("01930000-0000-7000-8000-0000000000b2");
        using SetChannelAccountManager packet = new() { ChannelAccountId = account, ManagerMemberId = manager };
        using SetChannelAccountManager copy = SetChannelAccountManager.Deserialize(packet.Serialize());
        Assert.Equal(account, copy.ChannelAccountId);
        Assert.Equal(manager, copy.ManagerMemberId);
    }

    [Fact]
    public void SetChannelAccountManager_StaticOpCode_Is0x400A()
        => Assert.Equal((ushort)0x400A, SetChannelAccountManager.StaticOpCode);

    [Fact]
    public void ChannelAccountWire_ManagerMemberId_RoundTrips()
    {
        Guid manager = Guid.Parse("01930000-0000-7000-8000-0000000000b3");
        using ListChannelAccountsReply reply = new()
        {
            Status = OpStatus.Ok,
            Accounts =
            [
                new ChannelAccountWire
                {
                    ChannelAccountId = Guid.Parse("01930000-0000-7000-8000-0000000000b4"),
                    Kind = ChannelKind.ZaloPersonal,
                    DisplayName = "Account",
                    State = ChannelAccountState.Active,
                    ManagerMemberId = manager,
                },
            ],
        };

        using ListChannelAccountsReply copy = ListChannelAccountsReply.Deserialize(reply.Serialize());
        Assert.Equal(manager, Assert.Single(copy.Accounts).ManagerMemberId);
    }

    [Fact]
    public void ChannelAccountWire_DefaultManagerMemberId_IsEmpty()
        => Assert.Equal(Guid.Empty, new ChannelAccountWire().ManagerMemberId);

    [Fact]
    public void AuditAction_ChannelAccountManagerValues_AreSeventeenAndEighteen()
    {
        Assert.Equal((byte)17, (byte)AuditAction.ChannelAccountManagerSet);
        Assert.Equal((byte)18, (byte)AuditAction.ChannelAccountManagerCleared);
    }

    [Fact]
    public void AuditTargetKind_ChannelAccount_IsFour()
        => Assert.Equal((byte)4, (byte)AuditTargetKind.ChannelAccount);
}
