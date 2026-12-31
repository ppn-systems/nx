// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Security;
using NSubstitute;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Session;
using Nx.Host.Tests.Realtime;
using Xunit;

namespace Nx.Host.Tests.Sessions;

/// <summary>Pins the organization-scoped member index of <see cref="ConnectionRegistry"/>.</summary>
public sealed class ConnectionRegistryMemberIndexTests
{
    private readonly RealtimeTestKit _kit = new();

    private static HashSet<ulong> Ids(IReadOnlyList<IConnection> connections)
    {
        HashSet<ulong> ids = [];
        foreach (IConnection connection in connections)
        {
            _ = ids.Add(connection.ConnectionId);
        }

        return ids;
    }

    [Fact]
    public void FindConnectionsByMember_ReturnsAllDevicesOfThatMemberOnly()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection first = _kit.Connect(organization, member);
        TestConnection second = _kit.Connect(organization, member);
        TestConnection other = _kit.Connect(organization, RealtimeIds.NewMember());

        HashSet<ulong> found = Ids(_kit.Registry.FindConnectionsByMember(organization, member));

        Assert.Equal(new HashSet<ulong> { first.Id, second.Id }, found);
        Assert.DoesNotContain(other.Id, found);
    }

    [Fact]
    public void FindConnectionsByMember_SameMemberIdInOtherOrganization_IsNotReturned()
    {
        OrganizationId organizationA = RealtimeIds.NewOrganization();
        OrganizationId organizationB = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection inA = _kit.Connect(organizationA, member);
        TestConnection inB = _kit.Connect(organizationB, member);

        Assert.Equal(new HashSet<ulong> { inA.Id }, Ids(_kit.Registry.FindConnectionsByMember(organizationA, member)));
        Assert.Equal(new HashSet<ulong> { inB.Id }, Ids(_kit.Registry.FindConnectionsByMember(organizationB, member)));
    }

    [Fact]
    public void FindConnectionsByMember_AfterClearPrincipal_NoLongerReturnsConnection()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection kept = _kit.Connect(organization, member);
        TestConnection cleared = _kit.Connect(organization, member);

        _kit.Registry.ClearPrincipal(cleared.Id);

        Assert.Equal(new HashSet<ulong> { kept.Id }, Ids(_kit.Registry.FindConnectionsByMember(organization, member)));

        _kit.Registry.ClearPrincipal(kept.Id);

        Assert.Empty(_kit.Registry.FindConnectionsByMember(organization, member));
    }

    [Fact]
    public void FindConnectionsByMember_AfterConnectionUnregistered_NoLongerReturnsConnection()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection kept = _kit.Connect(organization, member);
        TestConnection gone = _kit.Connect(organization, member);

        _kit.Hub.ConnectionUnregistered += Raise.Event<Action<IConnection>>(gone.Connection);

        Assert.Equal(new HashSet<ulong> { kept.Id }, Ids(_kit.Registry.FindConnectionsByMember(organization, member)));

        _kit.Hub.ConnectionUnregistered += Raise.Event<Action<IConnection>>(kept.Connection);

        Assert.Empty(_kit.Registry.FindConnectionsByMember(organization, member));
    }

    [Fact]
    public void FindConnectionsByMember_AfterDispose_ReturnsNothing()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        _ = _kit.Connect(organization, member);

        _kit.Registry.Dispose();

        Assert.Empty(_kit.Registry.FindConnectionsByMember(organization, member));
    }

    [Fact]
    public void BindPrincipal_RebindToDifferentMember_MovesIndexEntry()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId first = RealtimeIds.NewMember();
        MemberId second = RealtimeIds.NewMember();
        TestConnection connection = _kit.Connect(organization, first);

        _kit.Registry.BindPrincipal(connection.Connection, new AuthenticatedPrincipal(
            organization,
            second,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            RealtimeTestKit.Permissions(organization),
            0));

        Assert.Empty(_kit.Registry.FindConnectionsByMember(organization, first));
        Assert.Equal(new HashSet<ulong> { connection.Id }, Ids(_kit.Registry.FindConnectionsByMember(organization, second)));
    }

    [Fact]
    public void BindPrincipal_RebindToOtherOrganization_IsIsolatedFromOldOrganization()
    {
        OrganizationId organizationA = RealtimeIds.NewOrganization();
        OrganizationId organizationB = RealtimeIds.NewOrganization();
        MemberId memberM = RealtimeIds.NewMember();
        MemberId memberB = RealtimeIds.NewMember();
        DeviceSessionId oldSession = DeviceSessionId.NewVersion7();
        TestConnection connection = _kit.ConnectDevice(organizationA, memberM, oldSession);

        _kit.Registry.BindPrincipal(connection.Connection, new AuthenticatedPrincipal(
            organizationB,
            memberB,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            RealtimeTestKit.Permissions(organizationB),
            0));
        EffectivePermissionSet granted = RealtimeTestKit.Permissions(organizationA, "organization.member.read");

        _ = _kit.Registry.UpdateMemberPermissions(organizationA, memberM, granted, 1);

        Assert.Empty(_kit.Registry.FindConnectionsByMember(organizationA, memberM));
        Assert.Equal(new HashSet<ulong> { connection.Id }, Ids(_kit.Registry.FindConnectionsByMember(organizationB, memberB)));
        Assert.Empty(_kit.Registry.FindConnectionsByDeviceSession(organizationA, memberM, oldSession));
        Assert.True(_kit.Registry.TryGetPrincipal(connection.Id, out AuthenticatedPrincipal? principal));
        Assert.NotSame(granted, principal!.Permissions);
    }

    [Fact]
    public void FindConnectionsByDeviceSession_ReturnsOnlyMatchingSession()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        DeviceSessionId session = DeviceSessionId.NewVersion7();
        TestConnection match = _kit.ConnectDevice(organization, member, session);
        _ = _kit.ConnectDevice(organization, member, DeviceSessionId.NewVersion7());
        _ = _kit.ConnectDevice(RealtimeIds.NewOrganization(), member, session);

        IReadOnlyList<IConnection> found = _kit.Registry.FindConnectionsByDeviceSession(organization, member, session);

        Assert.Equal(new HashSet<ulong> { match.Id }, Ids(found));
    }

    [Fact]
    public void UpdateMemberPermissions_UpdatesEveryConnectionOfMemberAndNoOthers()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection first = _kit.Connect(organization, member);
        TestConnection second = _kit.Connect(organization, member);
        TestConnection other = _kit.Connect(organization, RealtimeIds.NewMember());
        TestConnection foreign = _kit.Connect(RealtimeIds.NewOrganization(), member);
        EffectivePermissionSet granted = RealtimeTestKit.Permissions(organization, "organization.member.read");

        _ = _kit.Registry.UpdateMemberPermissions(organization, member, granted, 1);

        foreach (TestConnection updated in new[] { first, second })
        {
            Assert.True(_kit.Registry.TryGetPrincipal(updated.Id, out AuthenticatedPrincipal? principal));
            Assert.Same(granted, principal!.Permissions);
            Assert.Equal(PermissionLevel.USER, updated.Connection.Level);
        }

        foreach (TestConnection untouched in new[] { other, foreign })
        {
            Assert.True(_kit.Registry.TryGetPrincipal(untouched.Id, out AuthenticatedPrincipal? principal));
            Assert.NotSame(granted, principal!.Permissions);
        }
    }

    [Fact]
    public void FindConnectionsByMember_WarmLookup_AllocatesNothing()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        for (int i = 0; i < 2_000; i++)
        {
            _ = _kit.Connect(organization, RealtimeIds.NewMember());
        }

        MemberId target = RealtimeIds.NewMember();
        _ = _kit.Connect(organization, target);

        _ = _kit.Registry.FindConnectionsByMember(organization, target);

        // The runtime can allocate once on this thread at any point. An allocation of the code under test
        // shows up in every measurement, so the smallest one is what the calls themselves allocate.
        long smallest = long.MaxValue;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1_000; i++)
            {
                _ = _kit.Registry.FindConnectionsByMember(organization, target);
            }

            smallest = Math.Min(smallest, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.Equal(0L, smallest);
    }
}
