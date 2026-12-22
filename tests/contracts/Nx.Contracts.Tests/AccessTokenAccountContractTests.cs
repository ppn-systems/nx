// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Contracts.Identity.Audit;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>Pins the audit values of channel accounts and keeps the access token off every S2C packet and wire DTO.</summary>
public sealed class AccessTokenAccountContractTests
{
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
