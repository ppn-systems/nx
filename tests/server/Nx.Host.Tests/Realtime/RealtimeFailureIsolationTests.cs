// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel.Routing;
using Nx.Handlers.Realtime;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class RealtimeFailureIsolationTests
{
    private readonly RealtimeTestKit _kit = new();

    private ConversationAudienceFanOut FanOut() => new(_kit.Broadcaster, _kit.Groups, _kit.Registry, new EveryoneAudienceResolver());

    private RealtimePublisher Publisher(IAudienceResolver? resolver = null)
        => new(RealtimeCollaborators.Create(_kit.Hub, _kit.Broadcaster, _kit.Groups, _kit.Registry, resolver));

    [Fact]
    public async Task FanOut_OneAssigneeConnectionFails_OtherAssigneesStillReceive()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        MemberId a = RealtimeIds.NewMember();
        MemberId b = RealtimeIds.NewMember();
        MemberId c = RealtimeIds.NewMember();
        TestConnection first = _kit.Connect(org, a, Permissions.OmnichannelConversationRead);
        TestConnection middle = _kit.Connect(org, b, Permissions.OmnichannelConversationRead);
        TestConnection last = _kit.Connect(org, c, Permissions.OmnichannelConversationRead);
        middle.ThrowOnSend = true;
        Audience audience = new(VisibilityMode.AssignedOnly, new List<Guid> { a.Value, b.Value, c.Value });
        using PacketScope<RoutingSettingsChangedEvent> lease = PacketFactory<RoutingSettingsChangedEvent>.Acquire();

        await this.FanOut().FanOutAsync(org, audience, lease.Value, CancellationToken.None);

        _ = Assert.Single(first.Received);
        Assert.Empty(middle.Received);
        _ = Assert.Single(last.Received);
    }

    [Fact]
    public async Task FanOut_ManagerMulticastFails_AssigneesStillReceive()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        MemberId a = RealtimeIds.NewMember();
        TestConnection assignee = _kit.Connect(org, a, Permissions.OmnichannelConversationRead);
        _kit.Broadcaster.ThrowOnMulticast = true;
        Audience audience = new(VisibilityMode.AssignedOnly, new List<Guid> { a.Value });
        using PacketScope<RoutingSettingsChangedEvent> lease = PacketFactory<RoutingSettingsChangedEvent>.Acquire();

        await this.FanOut().FanOutAsync(org, audience, lease.Value, CancellationToken.None);

        _ = Assert.Single(assignee.Received);
    }

    [Fact]
    public async Task QuickRepliesPersonal_OneConnectionFails_OtherOwnerConnectionsStillReceive()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        MemberId owner = RealtimeIds.NewMember();
        TestConnection first = _kit.Connect(org, owner);
        TestConnection failing = _kit.Connect(org, owner);
        TestConnection last = _kit.Connect(org, owner);
        failing.ThrowOnSend = true;
        await using RealtimePublisher publisher = this.Publisher();

        await publisher.PublishQuickRepliesChangedAsync(org, QuickReplyScope.Personal, owner, CancellationToken.None);

        _ = Assert.Single(first.Received);
        Assert.Empty(failing.Received);
        _ = Assert.Single(last.Received);
    }

    [Fact]
    public async Task Labels_OneConnectionFails_OtherConnectionsStillReceive()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        MemberId member = RealtimeIds.NewMember();
        TestConnection first = _kit.Connect(org, member);
        TestConnection failing = _kit.Connect(org, member);
        TestConnection last = _kit.Connect(org, member);
        failing.ThrowOnSend = true;
        await using RealtimePublisher publisher = this.Publisher();

        await publisher.PublishConversationLabelsChangedAsync(org, member, [], null, CancellationToken.None);

        _ = Assert.Single(first.Received);
        _ = Assert.Single(last.Received);
    }

    [Fact]
    public async Task Permissions_OneConnectionFails_OtherConnectionsStillReceive()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        MemberId member = RealtimeIds.NewMember();
        TestConnection first = _kit.Connect(org, member);
        TestConnection failing = _kit.Connect(org, member);
        TestConnection last = _kit.Connect(org, member);
        failing.ThrowOnSend = true;
        await using RealtimePublisher publisher = this.Publisher();

        await publisher.NotifyMemberPermissionsChangedAsync(org, member, RealtimeTestKit.Permissions(org, Permissions.OmnichannelConversationRead), 1, CancellationToken.None);

        _ = Assert.Single(first.Received);
        _ = Assert.Single(last.Received);
    }

    [Fact]
    public async Task SessionRevoke_SendFails_ConnectionIsStillDisconnected()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        MemberId member = RealtimeIds.NewMember();
        TestConnection failing = _kit.Connect(org, member);
        TestConnection other = _kit.Connect(org, member);
        failing.ThrowOnSend = true;
        await using RealtimePublisher publisher = this.Publisher();

        await publisher.DisconnectMemberAsync(org, member, Nx.Contracts.Identity.SessionRevokeReason.AdminRevoked, CancellationToken.None);

        Assert.Equal(["session revoked"], failing.Disconnects);
        Assert.Equal(["session revoked"], other.Disconnects);
    }

    [Fact]
    public async Task CrossOrganization_FailureInOrgA_DoesNotAffectOrgBDelivery()
    {
        OrganizationId orgA = RealtimeIds.NewOrg();
        OrganizationId orgB = RealtimeIds.NewOrg();
        MemberId member = RealtimeIds.NewMember();
        TestConnection inA = _kit.Connect(orgA, member);
        TestConnection inB = _kit.Connect(orgB, member);
        inA.ThrowOnSend = true;
        await using RealtimePublisher publisher = this.Publisher();

        await publisher.PublishQuickRepliesChangedAsync(orgA, QuickReplyScope.Personal, member, CancellationToken.None);
        await publisher.PublishQuickRepliesChangedAsync(orgB, QuickReplyScope.Personal, member, CancellationToken.None);

        Assert.Empty(inA.Received);
        _ = Assert.Single(inB.Received);
    }
}
