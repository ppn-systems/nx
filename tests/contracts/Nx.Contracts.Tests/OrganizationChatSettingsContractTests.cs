// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Settings.C2S;
using Nx.Contracts.Identity.Settings.S2C;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class OrganizationChatSettingsContractTests
{
    [Fact]
    public void GetOrganizationChatSettings_OpCode_Is0x1050() =>
        Assert.Equal((ushort)0x1050, GetOrganizationChatSettings.StaticOpCode);

    [Fact]
    public void GetOrganizationChatSettingsReply_OpCode_Is0x1051() =>
        Assert.Equal((ushort)0x1051, GetOrganizationChatSettingsReply.StaticOpCode);

    [Fact]
    public void SetChatReceiptsEnabled_OpCode_Is0x1052() =>
        Assert.Equal((ushort)0x1052, SetChatReceiptsEnabled.StaticOpCode);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SetChatReceiptsEnabled_RoundTrips_Enabled(bool enabled)
    {
        using SetChatReceiptsEnabled source = new() { Enabled = enabled };

        using SetChatReceiptsEnabled copy = SetChatReceiptsEnabled.Deserialize(source.Serialize());

        Assert.Equal(enabled, copy.Enabled);
    }

    [Fact]
    public void GetOrganizationChatSettingsReply_RoundTrips_StatusAndFlag()
    {
        using GetOrganizationChatSettingsReply source = new() { Status = OpStatus.Ok, ChatReceiptsEnabled = true };

        using GetOrganizationChatSettingsReply copy = GetOrganizationChatSettingsReply.Deserialize(source.Serialize());

        Assert.Equal(OpStatus.Ok, copy.Status);
        Assert.True(copy.ChatReceiptsEnabled);
    }

    [Fact]
    public void AuditAction_ChatReceipts_Values_Are42And43()
    {
        Assert.Equal(42, (int)AuditAction.ChatReceiptsEnabled);
        Assert.Equal(43, (int)AuditAction.ChatReceiptsDisabled);
    }
}
