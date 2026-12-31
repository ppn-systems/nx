// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Routing;
using Nx.Handlers.Realtime;
using NSubstitute;
using Nx.Handlers.Realtime.Notifiers;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class RealtimeFailureIsolationTests
{
    private readonly RealtimeTestKit _kit = new();

    private ConversationAudienceFanOut FanOut() => new(_kit.Broadcaster, _kit.Groups, _kit.Registry, new EveryoneAudienceResolver());

    private RealtimeCollaborators Collaborators(IAudienceResolver? resolver = null)
        => RealtimeCollaborators.Create(_kit.Hub, _kit.Broadcaster, _kit.Groups, _kit.Registry, resolver);

    private RealtimePublisher Publisher(IAudienceResolver? resolver = null)
        => new(this.Collaborators(resolver));

    [Fact]
    public async Task FanOut_OneAssigneeConnectionFails_OtherAssigneesStillReceive()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId a = RealtimeIds.NewMember();
        MemberId b = RealtimeIds.NewMember();
        MemberId c = RealtimeIds.NewMember();
        TestConnection first = _kit.Connect(organization, a, Permissions.OmnichannelConversationRead);
        TestConnection middle = _kit.Connect(organization, b, Permissions.OmnichannelConversationRead);
        TestConnection last = _kit.Connect(organization, c, Permissions.OmnichannelConversationRead);
        middle.ThrowOnSend = true;
        Audience audience = new(VisibilityMode.AssignedOnly, new List<Guid> { a.Value, b.Value, c.Value });
        using PacketScope<RoutingSettingsChangedEvent> lease = PacketFactory<RoutingSettingsChangedEvent>.Acquire();

        await this.FanOut().FanOutAsync(organization, audience, lease.Value, CancellationToken.None);

        _ = Assert.Single(first.Received);
        Assert.Empty(middle.Received);
        _ = Assert.Single(last.Received);
    }

    [Fact]
    public async Task FanOut_ManagerMulticastFails_AssigneesStillReceive()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId a = RealtimeIds.NewMember();
        TestConnection assignee = _kit.Connect(organization, a, Permissions.OmnichannelConversationRead);
        _kit.Broadcaster.ThrowOnMulticast = true;
        Audience audience = new(VisibilityMode.AssignedOnly, new List<Guid> { a.Value });
        using PacketScope<RoutingSettingsChangedEvent> lease = PacketFactory<RoutingSettingsChangedEvent>.Acquire();

        await this.FanOut().FanOutAsync(organization, audience, lease.Value, CancellationToken.None);

        _ = Assert.Single(assignee.Received);
    }

    [Fact]
    public async Task QuickRepliesPersonal_OneConnectionFails_OtherOwnerConnectionsStillReceive()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId owner = RealtimeIds.NewMember();
        TestConnection first = _kit.Connect(organization, owner);
        TestConnection failing = _kit.Connect(organization, owner);
        TestConnection last = _kit.Connect(organization, owner);
        failing.ThrowOnSend = true;
        RealtimeCollaborators realtime = this.Collaborators();

        await realtime.Catalogs.PublishQuickRepliesChangedAsync(organization, QuickReplyScope.Personal, owner, CancellationToken.None);

        _ = Assert.Single(first.Received);
        Assert.Empty(failing.Received);
        _ = Assert.Single(last.Received);
    }

    [Theory]
    [InlineData(nameof(RealtimeOperation.QrLoginUpdated))]
    [InlineData(nameof(RealtimeOperation.ConversationHistoryFetchFinished))]
    public async Task OmnichannelMemberSend_OneConnectionFails_OtherConnectionsStillReceive(string operation)
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection failing = _kit.Connect(organization, member);
        TestConnection second = _kit.Connect(organization, member);
        TestConnection third = _kit.Connect(organization, member);
        failing.ThrowOnSend = true;

        await OmnichannelNotices.PublishAsync(this.Collaborators(), operation, organization, member);

        Assert.Empty(failing.Received);
        _ = Assert.Single(second.Received);
        _ = Assert.Single(third.Received);
    }

    [Theory]
    [InlineData(nameof(RealtimeOperation.QrLoginUpdated))]
    [InlineData(nameof(RealtimeOperation.ConversationHistoryFetchFinished))]
    public async Task OmnichannelMemberSend_DisposedConnection_IsSkippedAndTheNextStillReceives(string operation)
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection disposed = _kit.Connect(organization, member);
        TestConnection next = _kit.Connect(organization, member);
        _ = disposed.Connection.IsDisposed.Returns(true);

        await OmnichannelNotices.PublishAsync(this.Collaborators(), operation, organization, member);

        Assert.Empty(disposed.Received);
        _ = Assert.Single(next.Received);
    }

    [Fact]
    public async Task Labels_OneConnectionFails_OtherConnectionsStillReceive()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection first = _kit.Connect(organization, member);
        TestConnection failing = _kit.Connect(organization, member);
        TestConnection last = _kit.Connect(organization, member);
        failing.ThrowOnSend = true;
        await using RealtimePublisher publisher = this.Publisher();

        await publisher.PublishConversationLabelsChangedAsync(organization, member, [], null, CancellationToken.None);

        _ = Assert.Single(first.Received);
        _ = Assert.Single(last.Received);
    }

    [Fact]
    public async Task Permissions_OneConnectionFails_OtherConnectionsStillReceive()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection first = _kit.Connect(organization, member);
        TestConnection failing = _kit.Connect(organization, member);
        TestConnection last = _kit.Connect(organization, member);
        failing.ThrowOnSend = true;
        await using RealtimePublisher publisher = this.Publisher();

        await publisher.NotifyMemberPermissionsChangedAsync(organization, member, RealtimeTestKit.Permissions(organization, Permissions.OmnichannelConversationRead), 1, CancellationToken.None);

        _ = Assert.Single(first.Received);
        _ = Assert.Single(last.Received);
    }

    [Fact]
    public async Task SessionRevoke_SendFails_ConnectionIsStillDisconnected()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection failing = _kit.Connect(organization, member);
        TestConnection other = _kit.Connect(organization, member);
        failing.ThrowOnSend = true;
        await using RealtimePublisher publisher = this.Publisher();

        await publisher.DisconnectMemberAsync(organization, member, Nx.Contracts.Identity.Sessions.SessionRevokeReason.AdminRevoked, CancellationToken.None);

        Assert.Equal(["session revoked"], failing.Disconnects);
        Assert.Equal(["session revoked"], other.Disconnects);
    }

    [Fact]
    public async Task CrossOrganization_FailureInOrganizationA_DoesNotAffectOrganizationBDelivery()
    {
        OrganizationId organizationA = RealtimeIds.NewOrganization();
        OrganizationId organizationB = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection inA = _kit.Connect(organizationA, member);
        TestConnection inB = _kit.Connect(organizationB, member);
        inA.ThrowOnSend = true;
        RealtimeCollaborators realtime = this.Collaborators();

        await realtime.Catalogs.PublishQuickRepliesChangedAsync(organizationA, QuickReplyScope.Personal, member, CancellationToken.None);
        await realtime.Catalogs.PublishQuickRepliesChangedAsync(organizationB, QuickReplyScope.Personal, member, CancellationToken.None);

        Assert.Empty(inA.Received);
        _ = Assert.Single(inB.Received);
    }
}
