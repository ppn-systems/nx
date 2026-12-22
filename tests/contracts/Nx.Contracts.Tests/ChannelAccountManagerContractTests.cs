// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel.Accounts;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>Wire guards for the channel account manager appointment (packet, wire field, audit values).</summary>
public sealed class ChannelAccountManagerContractTests
{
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
