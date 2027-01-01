// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Xunit;

namespace Nx.UI.Tests.Channels;

public sealed class ThreadMarkerPolicyTests
{
    private static ConversationRoomItem Room(ChannelKind? channel, bool group, WorkspaceSection section = WorkspaceSection.Omnichannel) => new()
    {
        RoomId = System.Guid.NewGuid(),
        Section = section,
        Kind = section == WorkspaceSection.Omnichannel ? ConversationKind.ExternalCustomer : ConversationKind.PublicChannel,
        Title = "t",
        ExternalChannel = channel,
        IsGroup = group,
    };

    [Theory]
    [InlineData(ChannelKind.ZaloPersonal, false, true)]
    [InlineData(ChannelKind.ZaloPersonal, true, true)]
    [InlineData(ChannelKind.FacebookPage, false, false)]
    [InlineData(ChannelKind.FacebookPage, true, false)]
    [InlineData((ChannelKind)99, false, false)]
    [InlineData(null, false, false)]
    public void Offers_FollowsTheCapabilityTable(ChannelKind? channel, bool group, bool expected)
        => Assert.Equal(expected, ThreadMarkerPolicy.Offers(Room(channel, group)));

    [Fact]
    public void Offers_InternalRoom_IsFalse()
        => Assert.False(ThreadMarkerPolicy.Offers(Room(null, false, WorkspaceSection.InternalChat)));

    [Theory]
    [InlineData(OmnichannelPermissions.Assign, false, true)]
    [InlineData(OmnichannelPermissions.Read, true, true)]
    [InlineData(OmnichannelPermissions.Read, false, false)]
    [InlineData(null, true, false)]
    [InlineData(null, false, false)]
    public void Allows_AssignOrReadPlusManager(string? node, bool manager, bool expected)
    {
        OmnichannelPermissionSet set = node is null ? OmnichannelPermissionSet.Empty : OmnichannelPermissionSet.Create(node);
        Assert.Equal(expected, ThreadMarkerPolicy.Allows(Room(ChannelKind.ZaloPersonal, false), set, manager));
    }

    [Fact]
    public void Allows_FacebookRoom_IsFalseEvenWithAssign()
        => Assert.False(ThreadMarkerPolicy.Allows(Room(ChannelKind.FacebookPage, false), FakeWorkspaceData.AllPermissions, true));
}
