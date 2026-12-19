// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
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
        OrganizationId org = RealtimeIds.NewOrg();
        OrganizationId otherOrg = RealtimeIds.NewOrg();
        MemberId member = RealtimeIds.NewMember();
        TestConnection target = _kit.Connect(org, member);
        TestConnection foreign = _kit.Connect(otherOrg, member);

        await this.Create().DisconnectMemberAsync(org, member, SessionRevokeReason.AdminRevoked, CancellationToken.None);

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
    public async Task DisconnectDeviceSession_OnlyTargetsThatDeviceSession()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        MemberId member = RealtimeIds.NewMember();
        DeviceSessionId revoked = DeviceSessionId.NewVersion7();
        TestConnection target = _kit.ConnectDevice(org, member, revoked);
        TestConnection sibling = _kit.ConnectDevice(org, member, DeviceSessionId.NewVersion7());

        await this.Create().DisconnectDeviceSessionAsync(org, member, revoked, SessionRevokeReason.UserSignOut, CancellationToken.None);

        Assert.Equal(["session revoked"], target.Disconnects);
        Assert.Equal([SessionRevokedEvent.StaticOpCode], target.OpCodes);
        Assert.Empty(sibling.Received);
        Assert.Empty(sibling.Disconnects);
    }

    [Fact]
    public async Task NotifyMemberPermissionsChanged_UpdatesPrincipalThenSyncsGroupsThenSendsPacket()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        MemberId member = RealtimeIds.NewMember();
        TestConnection connection = _kit.Connect(org, member);
        EffectivePermissionSet granted = RealtimeTestKit.Permissions(
            org,
            Permissions.OmnichannelConversationRead,
            Permissions.OmnichannelConversationAssign);

        await this.Create().NotifyMemberPermissionsChangedAsync(org, member, granted, 5, CancellationToken.None);

        Assert.True(_kit.Registry.TryGetPrincipal(connection.Id, out AuthenticatedPrincipal? principal));
        Assert.Same(granted, principal!.Permissions);
        IReadOnlyList<string> log = _kit.Log;
        Assert.Equal(
            [
                "add:" + connection.Id + ":" + RealtimeIds.Omnichannel(org),
                "add:" + connection.Id + ":" + RealtimeIds.OmnichannelManager(org),
                "remove:" + connection.Id + ":" + RealtimeIds.OmnichannelAccountManager(org),
                "send:" + connection.Id + ":" + Hex(MemberPermissionsChangedEvent.StaticOpCode),
            ],
            log);
    }

    [Fact]
    public async Task NotifyMemberPermissionsChanged_OtherOrganizationSameMemberId_IsNotNotified()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        OrganizationId otherOrg = RealtimeIds.NewOrg();
        MemberId member = RealtimeIds.NewMember();
        TestConnection foreign = _kit.Connect(otherOrg, member);
        EffectivePermissionSet granted = RealtimeTestKit.Permissions(org, Permissions.OmnichannelConversationRead);

        await this.Create().NotifyMemberPermissionsChangedAsync(org, member, granted, 1, CancellationToken.None);

        Assert.Empty(foreign.Received);
        Assert.Empty(_kit.Groups.Operations);
        Assert.True(_kit.Registry.TryGetPrincipal(foreign.Id, out AuthenticatedPrincipal? principal));
        Assert.NotSame(granted, principal!.Permissions);
    }
}
