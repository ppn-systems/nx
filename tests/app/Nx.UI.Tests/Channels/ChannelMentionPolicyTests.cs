// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Xunit;

namespace Nx.UI.Tests.Channels;

public sealed class ChannelMentionPolicyTests
{
    private static ConversationRoomItem Room(ChannelKind? kind, bool group, WorkspaceSection section = WorkspaceSection.Omnichannel)
        => new()
        {
            RoomId = Guid.NewGuid(),
            Section = section,
            Kind = group ? ConversationKind.ExternalCustomer : ConversationKind.Direct,
            Title = "Nhóm",
            ExternalChannel = kind,
            IsGroup = group,
        };

    [Fact]
    public void Offers_IsTrue_ForAGroupRoomWhoseChannelHasTheMentionCapability()
    {
        int checkedKinds = 0;
        foreach (ChannelKind kind in Enum.GetValues<ChannelKind>())
        {
            if (ChannelCapabilitiesTable.For(kind).Mentions)
            {
                Assert.True(ChannelMentionPolicy.Offers(Room(kind, group: true)));
                checkedKinds++;
            }
        }

        Assert.True(checkedKinds > 0);
    }

    [Fact]
    public void Offers_IsFalse_ForADirectRoom()
    {
        foreach (ChannelKind kind in Enum.GetValues<ChannelKind>())
        {
            Assert.False(ChannelMentionPolicy.Offers(Room(kind, group: false)));
        }
    }

    [Fact]
    public void Offers_IsFalse_ForAGroupRoomWhoseChannelLacksTheCapability()
    {
        int checkedKinds = 0;
        foreach (ChannelKind kind in Enum.GetValues<ChannelKind>())
        {
            if (!ChannelCapabilitiesTable.For(kind).Mentions)
            {
                Assert.False(ChannelMentionPolicy.Offers(Room(kind, group: true)));
                checkedKinds++;
            }
        }

        Assert.True(checkedKinds > 0);
    }

    [Fact]
    public void Offers_IsFalse_ForAnInternalRoom()
        => Assert.False(ChannelMentionPolicy.Offers(Room(null, group: true, WorkspaceSection.InternalChat)));
}
