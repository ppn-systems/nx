// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity.Roles.S2C;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Realtime;
using Nx.Handlers.Session;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class SessionRealtimeControlTests
{
    private readonly RealtimeTestKit _kit = new();

    private SessionRealtimeControl Create()
        => new(_kit.Registry, new ConnectionGroupMembership(_kit.Hub, _kit.Groups, _kit.Registry));

    private static string Hex(ushort opCode) => opCode.ToString("X4", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task DisconnectMember_SendsSessionRevokedThenDisconnects_OnlyForThatOrganizationsConnections()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        OrganizationId otherOrganization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection target = _kit.Connect(organization, member);
        TestConnection foreign = _kit.Connect(otherOrganization, member);

        await this.Create().DisconnectMemberAsync(organization, member, SessionRevokeReason.AdminRevoked, CancellationToken.None);

        Assert.Equal(
            ["send:" + target.Id + ":" + Hex(SessionRevokedEvent.StaticOpCode), "disconnect:" + target.Id + ":session revoked"],
            _kit.Log);
        Assert.Equal(["session revoked"], target.Disconnects);
        Assert.Empty(foreign.Received);
        Assert.Empty(foreign.Disconnects);
        Assert.False(_kit.Registry.TryGetPrincipal(target.Id, out AuthenticatedPrincipal? _));
        Assert.True(_kit.Registry.TryGetPrincipal(foreign.Id, out AuthenticatedPrincipal? _));
    }

    [Fact]
    public async Task DisconnectMember_WhoseNoticesNeverEnd_TellsBothAtOnce_AndClosesBoth()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TaskCompletionSource never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TestConnection first = _kit.Connect(organization, member);
        TestConnection second = _kit.Connect(organization, member);
        first.SendGate = never.Task;
        second.SendGate = never.Task;

        Task closing = this.Create().DisconnectMemberAsync(organization, member, SessionRevokeReason.AdminRevoked, CancellationToken.None);

        // Neither send has ended, so neither device waited for the other.
        Assert.Equal([SessionRevokedEvent.StaticOpCode], first.OpCodes);
        Assert.Equal([SessionRevokedEvent.StaticOpCode], second.OpCodes);
        await closing.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(["session revoked"], first.Disconnects);
        Assert.Equal(["session revoked"], second.Disconnects);
    }

    [Fact]
    public async Task DisconnectDeviceSession_OnlyTargetsThatDeviceSession()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        DeviceSessionId revoked = DeviceSessionId.NewVersion7();
        TestConnection target = _kit.ConnectDevice(organization, member, revoked);
        TestConnection sibling = _kit.ConnectDevice(organization, member, DeviceSessionId.NewVersion7());

        await this.Create().DisconnectDeviceSessionAsync(organization, member, revoked, SessionRevokeReason.UserSignOut, CancellationToken.None);

        Assert.Equal(["session revoked"], target.Disconnects);
        Assert.Equal([SessionRevokedEvent.StaticOpCode], target.OpCodes);
        Assert.Empty(sibling.Received);
        Assert.Empty(sibling.Disconnects);
    }

    [Fact]
    public async Task NotifyMemberPermissionsChanged_UpdatesPrincipalThenSyncsGroupsThenSendsPacket()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection connection = _kit.Connect(organization, member);
        EffectivePermissionSet granted = RealtimeTestKit.Permissions(
            organization,
            Permissions.OmnichannelConversationRead,
            Permissions.OmnichannelConversationAssign);

        await this.Create().NotifyMemberPermissionsChangedAsync(organization, member, granted, 5, CancellationToken.None);

        Assert.True(_kit.Registry.TryGetPrincipal(connection.Id, out AuthenticatedPrincipal? principal));
        Assert.Same(granted, principal!.Permissions);
        IReadOnlyList<string> log = _kit.Log;
        Assert.Equal(
            [
                "add:" + connection.Id + ":" + RealtimeIds.Omnichannel(organization),
                "add:" + connection.Id + ":" + RealtimeIds.OmnichannelManager(organization),
                "remove:" + connection.Id + ":" + RealtimeIds.OmnichannelAccountManager(organization),
                "send:" + connection.Id + ":" + Hex(MemberPermissionsChangedEvent.StaticOpCode),
            ],
            log);
    }

    [Fact]
    public async Task NotifyMemberPermissionsChanged_OtherOrganizationSameMemberId_IsNotNotified()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        OrganizationId otherOrganization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection foreign = _kit.Connect(otherOrganization, member);
        EffectivePermissionSet granted = RealtimeTestKit.Permissions(organization, Permissions.OmnichannelConversationRead);

        await this.Create().NotifyMemberPermissionsChangedAsync(organization, member, granted, 1, CancellationToken.None);

        Assert.Empty(foreign.Received);
        Assert.Empty(_kit.Groups.Operations);
        Assert.True(_kit.Registry.TryGetPrincipal(foreign.Id, out AuthenticatedPrincipal? principal));
        Assert.NotSame(granted, principal!.Permissions);
    }
}
