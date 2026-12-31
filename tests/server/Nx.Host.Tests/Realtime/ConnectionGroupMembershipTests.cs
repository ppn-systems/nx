// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Realtime;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class ConnectionGroupMembershipTests
{
    private readonly RealtimeTestKit _kit = new();

    [Fact]
    public async Task JoinAuthenticatedGroups_PlainMember_JoinsOrganizationAndMemberGroupsOnly()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection connection = _kit.Connect(organization, member);
        ConnectionGroupMembership membership = new(_kit.Hub, _kit.Groups, _kit.Registry);

        await membership.JoinAuthenticatedGroupsAsync(connection.Id, organization, member, CancellationToken.None);

        string[] groups = [.. _kit.Groups.AddedGroups(connection.Id).OrderBy(g => g, System.StringComparer.Ordinal)];
        string[] expected = [.. new[] { RealtimeIds.Organization(organization), RealtimeIds.Member(organization, member) }.OrderBy(g => g, System.StringComparer.Ordinal)];
        Assert.Equal(expected, groups);
        Assert.DoesNotContain(groups, g => g.StartsWith("omni", System.StringComparison.Ordinal));
    }

    [Fact]
    public async Task JoinAuthenticatedGroups_ReaderManagerAndAccountManager_JoinsAllThreeOmnichannelGroups()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection connection = _kit.Connect(
            organization,
            member,
            Permissions.OmnichannelConversationRead,
            Permissions.OmnichannelConversationAssign,
            Permissions.OmnichannelChannelAccountManage);
        ConnectionGroupMembership membership = new(_kit.Hub, _kit.Groups, _kit.Registry);

        await membership.JoinAuthenticatedGroupsAsync(connection.Id, organization, member, CancellationToken.None);

        IReadOnlyList<string> groups = _kit.Groups.AddedGroups(connection.Id);
        Assert.Contains(RealtimeIds.Omnichannel(organization), groups);
        Assert.Contains(RealtimeIds.OmnichannelManager(organization), groups);
        Assert.Contains(RealtimeIds.OmnichannelAccountManager(organization), groups);
    }

    [Fact]
    public async Task JoinAuthenticatedGroups_ReaderWithoutAssign_DoesNotJoinManagerGroup()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection connection = _kit.Connect(organization, member, Permissions.OmnichannelConversationRead);
        ConnectionGroupMembership membership = new(_kit.Hub, _kit.Groups, _kit.Registry);

        await membership.JoinAuthenticatedGroupsAsync(connection.Id, organization, member, CancellationToken.None);

        IReadOnlyList<string> groups = _kit.Groups.AddedGroups(connection.Id);
        Assert.Contains(RealtimeIds.Omnichannel(organization), groups);
        Assert.DoesNotContain(RealtimeIds.OmnichannelManager(organization), groups);
        Assert.DoesNotContain(RealtimeIds.OmnichannelAccountManager(organization), groups);
    }

    [Fact]
    public async Task AddMemberToRoomGroup_OnlyJoinsConnectionsOfThatMemberInThatOrganization()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        OrganizationId otherOrganization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        RoomId room = RoomId.NewVersion7();
        TestConnection own = _kit.Connect(organization, member);
        TestConnection foreign = _kit.Connect(otherOrganization, member);
        TestConnection otherMember = _kit.Connect(organization, RealtimeIds.NewMember());
        ConnectionGroupMembership membership = new(_kit.Hub, _kit.Groups, _kit.Registry);

        await membership.AddMemberToRoomGroupAsync(organization, member, room, CancellationToken.None);

        Assert.Equal([RealtimeIds.Room(organization, room)], _kit.Groups.AddedGroups(own.Id));
        Assert.Empty(_kit.Groups.AddedGroups(foreign.Id));
        Assert.Empty(_kit.Groups.AddedGroups(otherMember.Id));
    }

    [Fact]
    public async Task SyncOmnichannelGroups_RevokedRead_RemovesAllThreeGroups()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection connection = _kit.Connect(organization, member);
        ConnectionGroupMembership membership = new(_kit.Hub, _kit.Groups, _kit.Registry);

        await membership.SyncOmnichannelGroupsAsync(organization, connection.Connection, RealtimeTestKit.Permissions(organization), CancellationToken.None);

        string[] removed = [.. _kit.Groups.Operations.Where(o => o.Operation == "remove").Select(o => o.Group)];
        Assert.Equal(
            [RealtimeIds.Omnichannel(organization), RealtimeIds.OmnichannelManager(organization), RealtimeIds.OmnichannelAccountManager(organization)],
            removed);
        Assert.Empty(_kit.Groups.AddedGroups(connection.Id));
    }
}
