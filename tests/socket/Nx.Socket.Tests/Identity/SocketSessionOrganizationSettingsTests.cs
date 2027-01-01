// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Contracts.Identity.Settings.C2S;
using Nx.Contracts.Identity.Settings.S2C;
using Nx.Socket.Identity.Organizations;
using Xunit;

namespace Nx.Socket.Tests.Identity;

public sealed class SocketSessionOrganizationSettingsTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SetChatReceiptsEnabled_Populate_RoundTripsEnabled(bool enabled)
    {
        using SetChatReceiptsEnabled request = new();
        OrganizationSettingsSocketClient.PopulateSetChatReceiptsEnabled(request, enabled);

        using SetChatReceiptsEnabled copy = SetChatReceiptsEnabled.Deserialize(request.Serialize());

        Assert.Equal(enabled, copy.Enabled);
    }

    [Fact]
    public void GetOrganizationChatSettings_ErrorStatus_ReturnsFalseFlag()
    {
        using GetOrganizationChatSettingsReply forbidden = new() { Status = OpStatus.Forbidden, ChatReceiptsEnabled = true };
        using GetOrganizationChatSettingsReply ok = new() { Status = OpStatus.Ok, ChatReceiptsEnabled = true };

        Assert.Equal((OpStatus.Forbidden, false), OrganizationSettingsSocketClient.ToChatSettingsOutcome(forbidden));
        Assert.Equal((OpStatus.Ok, true), OrganizationSettingsSocketClient.ToChatSettingsOutcome(ok));
    }
}
