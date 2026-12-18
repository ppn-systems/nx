// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Realtime;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class ConnectionGroupMembershipTests
{
    private readonly RealtimeTestKit _kit = new();

    [Fact]
    public async Task JoinAuthenticatedGroups_PlainMember_JoinsOrganizationAndMemberGroupsOnly()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        MemberId member = RealtimeIds.NewMember();
        TestConnection connection = _kit.Connect(org, member);
        ConnectionGroupMembership membership = new(_kit.Hub, _kit.Groups, _kit.Registry);

        await membership.JoinAuthenticatedGroupsAsync(connection.Id, org, member, CancellationToken.None);

        string[] groups = [.. _kit.Groups.AddedGroups(connection.Id).OrderBy(g => g, System.StringComparer.Ordinal)];
        string[] expected = [.. new[] { RealtimeIds.Organization(org), RealtimeIds.Member(org, member) }.OrderBy(g => g, System.StringComparer.Ordinal)];
        Assert.Equal(expected, groups);
        Assert.DoesNotContain(groups, g => g.StartsWith("omni", System.StringComparison.Ordinal));
    }

    [Fact]
    public async Task JoinAuthenticatedGroups_ReaderManagerAndAccountManager_JoinsAllThreeOmnichannelGroups()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        MemberId member = RealtimeIds.NewMember();
        TestConnection connection = _kit.Connect(
            org,
            member,
            Permissions.OmnichannelConversationRead,
            Permissions.OmnichannelConversationAssign,
            Permissions.OmnichannelChannelAccountManage);
        ConnectionGroupMembership membership = new(_kit.Hub, _kit.Groups, _kit.Registry);

        await membership.JoinAuthenticatedGroupsAsync(connection.Id, org, member, CancellationToken.None);

        IReadOnlyList<string> groups = _kit.Groups.AddedGroups(connection.Id);
        Assert.Contains(RealtimeIds.Omnichannel(org), groups);
        Assert.Contains(RealtimeIds.OmnichannelManager(org), groups);
        Assert.Contains(RealtimeIds.OmnichannelAccountManager(org), groups);
    }

    [Fact]
    public async Task JoinAuthenticatedGroups_ReaderWithoutAssign_DoesNotJoinManagerGroup()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        MemberId member = RealtimeIds.NewMember();
        TestConnection connection = _kit.Connect(org, member, Permissions.OmnichannelConversationRead);
        ConnectionGroupMembership membership = new(_kit.Hub, _kit.Groups, _kit.Registry);

        await membership.JoinAuthenticatedGroupsAsync(connection.Id, org, member, CancellationToken.None);

        IReadOnlyList<string> groups = _kit.Groups.AddedGroups(connection.Id);
        Assert.Contains(RealtimeIds.Omnichannel(org), groups);
        Assert.DoesNotContain(RealtimeIds.OmnichannelManager(org), groups);
        Assert.DoesNotContain(RealtimeIds.OmnichannelAccountManager(org), groups);
    }

    [Fact]
    public async Task AddMemberToRoomGroup_OnlyJoinsConnectionsOfThatMemberInThatOrganization()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        OrganizationId otherOrg = RealtimeIds.NewOrg();
        MemberId member = RealtimeIds.NewMember();
        RoomId room = RoomId.NewVersion7();
        TestConnection own = _kit.Connect(org, member);
        TestConnection foreign = _kit.Connect(otherOrg, member);
        TestConnection otherMember = _kit.Connect(org, RealtimeIds.NewMember());
        ConnectionGroupMembership membership = new(_kit.Hub, _kit.Groups, _kit.Registry);

        await membership.AddMemberToRoomGroupAsync(org, member, room, CancellationToken.None);

        Assert.Equal([RealtimeIds.Room(org, room)], _kit.Groups.AddedGroups(own.Id));
        Assert.Empty(_kit.Groups.AddedGroups(foreign.Id));
        Assert.Empty(_kit.Groups.AddedGroups(otherMember.Id));
    }

    [Fact]
    public async Task SyncOmnichannelGroups_RevokedRead_RemovesAllThreeGroups()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        MemberId member = RealtimeIds.NewMember();
        TestConnection connection = _kit.Connect(org, member);
        ConnectionGroupMembership membership = new(_kit.Hub, _kit.Groups, _kit.Registry);

        await membership.SyncOmnichannelGroupsAsync(org, connection.Connection, RealtimeTestKit.Permissions(org), CancellationToken.None);

        string[] removed = [.. _kit.Groups.Operations.Where(o => o.Operation == "remove").Select(o => o.Group)];
        Assert.Equal(
            [RealtimeIds.Omnichannel(org), RealtimeIds.OmnichannelManager(org), RealtimeIds.OmnichannelAccountManager(org)],
            removed);
        Assert.Empty(_kit.Groups.AddedGroups(connection.Id));
    }
}
