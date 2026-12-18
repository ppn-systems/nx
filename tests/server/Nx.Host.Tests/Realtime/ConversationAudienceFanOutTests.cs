// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.S2C;
using Nalix.Codec.Pooling;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel.Routing;
using Nx.Handlers.Realtime;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class ConversationAudienceFanOutTests
{
    private readonly RealtimeTestKit _kit = new();

    private ConversationAudienceFanOut Create(IAudienceResolver resolver)
        => new(_kit.Broadcaster, _kit.Groups, _kit.Registry, resolver);

    [Fact]
    public async Task ResolveAudience_ManagersOnlyResolver_ReturnsAssignedOnlyWithNoAssignees()
    {
        Audience audience = await this.Create(new ManagersOnlyAudienceResolver(RealtimeFailureLog.Disabled))
            .ResolveAudienceAsync(RealtimeIds.NewOrg(), Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(VisibilityMode.AssignedOnly, audience.Visibility);
        Assert.Empty(audience.AssigneeMemberIds);
    }

    [Fact]
    public async Task ResolveAudience_EveryoneResolver_ReturnsEveryone()
    {
        Audience audience = await this.Create(new EveryoneAudienceResolver())
            .ResolveAudienceAsync(RealtimeIds.NewOrg(), Guid.NewGuid(), CancellationToken.None);

        Assert.Same(Audience.Everyone, audience);
    }

    [Fact]
    public async Task ResolveAudience_ResolverThrows_FailsClosedToAssignedOnlyWithNoAssignees()
    {
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver.ResolveAsync(default, default, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("boom"));

        Audience audience = await this.Create(resolver).ResolveAudienceAsync(RealtimeIds.NewOrg(), Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(VisibilityMode.AssignedOnly, audience.Visibility);
        Assert.Empty(audience.AssigneeMemberIds);
    }

    [Fact]
    public async Task ResolveAudience_ResolverCancelled_PropagatesOperationCanceled()
    {
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver.ResolveAsync(default, default, default).ThrowsAsyncForAnyArgs(new OperationCanceledException());

        _ = await Assert.ThrowsAsync<OperationCanceledException>(
            () => this.Create(resolver).ResolveAudienceAsync(RealtimeIds.NewOrg(), Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task FanOut_AllVisibility_MulticastsToOmniGroup()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        TestConnection reader = _kit.Connect(org, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(org), reader.Connection, CancellationToken.None);
        using PacketScope<RoutingSettingsChangedEvent> lease = PacketFactory<RoutingSettingsChangedEvent>.Acquire();

        await this.Create(new EveryoneAudienceResolver()).FanOutAsync(org, Audience.Everyone, lease.Value, CancellationToken.None);

        Assert.Equal(RealtimeIds.Omnichannel(org), Assert.Single(_kit.Broadcaster.Multicasts).Group);
        Assert.Equal([RoutingSettingsChangedEvent.StaticOpCode], reader.OpCodes);
    }

    [Fact]
    public async Task FanOut_AssignedOnly_MulticastsToManagersThenSendsToAssigneeReadersOnly()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        OrganizationId otherOrg = RealtimeIds.NewOrg();
        MemberId manager = RealtimeIds.NewMember();
        MemberId agent = RealtimeIds.NewMember();
        MemberId noRead = RealtimeIds.NewMember();
        TestConnection managerConnection = _kit.Connect(org, manager, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);
        TestConnection agentConnection = _kit.Connect(org, agent, Permissions.OmnichannelConversationRead);
        TestConnection noReadConnection = _kit.Connect(org, noRead);
        TestConnection foreignAgent = _kit.Connect(otherOrg, agent, Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.OmnichannelManager(org), managerConnection.Connection, CancellationToken.None);
        Audience audience = new(VisibilityMode.AssignedOnly, new List<Guid> { manager.Value, agent.Value, noRead.Value });
        using PacketScope<RoutingSettingsChangedEvent> lease = PacketFactory<RoutingSettingsChangedEvent>.Acquire();

        await this.Create(new EveryoneAudienceResolver()).FanOutAsync(org, audience, lease.Value, CancellationToken.None);

        Assert.Equal(RealtimeIds.OmnichannelManager(org), Assert.Single(_kit.Broadcaster.Multicasts).Group);
        _ = Assert.Single(managerConnection.Received);
        _ = Assert.Single(agentConnection.Received);
        Assert.Empty(noReadConnection.Received);
        Assert.Empty(foreignAgent.Received);
    }
}
