// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Linking.C2S;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>Wire guards for the access-token connect packet and its audit values.</summary>
public sealed class AccessTokenAccountContractTests
{
    [Fact]
    public void ConnectAccessTokenAccount_RoundTripsAllFields()
    {
        Guid account = Guid.Parse("01930000-0000-7000-8000-0000000000c1");
        using ConnectAccessTokenAccount packet = new()
        {
            ChannelAccountId = account,
            Kind = ChannelKind.FacebookPage,
            ExternalAccountId = "123456789",
            DisplayName = "Shop",
            AccessToken = "EAAFAKE.token_1~x-y",
        };
        using ConnectAccessTokenAccount copy = ConnectAccessTokenAccount.Deserialize(packet.Serialize());
        Assert.Equal(account, copy.ChannelAccountId);
        Assert.Equal(ChannelKind.FacebookPage, copy.Kind);
        Assert.Equal("123456789", copy.ExternalAccountId);
        Assert.Equal("Shop", copy.DisplayName);
        Assert.Equal("EAAFAKE.token_1~x-y", copy.AccessToken);
    }

    [Fact]
    public void ConnectAccessTokenAccount_StaticOpCode_Is0x400C()
        => Assert.Equal((ushort)0x400C, ConnectAccessTokenAccount.StaticOpCode);

    [Fact]
    public void AuditAction_ChannelAccountConnectedAndDisconnected_AreNineteenAndTwenty()
    {
        Assert.Equal((byte)19, (byte)AuditAction.ChannelAccountConnected);
        Assert.Equal((byte)20, (byte)AuditAction.ChannelAccountDisconnected);
    }

    [Fact]
    public void AuditAction_ReloginAndTokenUpdated_AreTwentyOneAndTwentyTwo()
    {
        Assert.Equal((byte)21, (byte)AuditAction.ChannelAccountRelogin);
        Assert.Equal((byte)22, (byte)AuditAction.ChannelAccountTokenUpdated);
    }

    [Fact]
    public void AccessToken_IsNeverDeclaredOnAnyS2CPacketOrWireDto()
    {
        string[] offenders =
        [
            .. ContractReflection.GetPackets()
                .Where(static t => (t.Namespace ?? string.Empty).EndsWith(".S2C", StringComparison.Ordinal))
                .Concat(ContractReflection.GetWireDtos())
                .Where(static t => t.GetProperty("AccessToken") is not null)
                .Select(static t => t.FullName!),
        ];

        Assert.True(offenders.Length == 0, "AccessToken must stay write-only: " + string.Join(", ", offenders));
    }
}
