// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Routing;
using Nx.Handlers.Realtime;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Handlers.Realtime.Notifiers;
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
            .ResolveAudienceAsync(RealtimeIds.NewOrganization(), Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(VisibilityMode.AssignedOnly, audience.Visibility);
        Assert.Empty(audience.AssigneeMemberIds);
    }

    [Fact]
    public async Task ResolveAudience_EveryoneResolver_ReturnsEveryone()
    {
        Audience audience = await this.Create(new EveryoneAudienceResolver())
            .ResolveAudienceAsync(RealtimeIds.NewOrganization(), Guid.NewGuid(), CancellationToken.None);

        Assert.Same(Audience.Everyone, audience);
    }

    [Fact]
    public async Task ResolveAudience_ResolverThrows_FailsClosedToAssignedOnlyWithNoAssignees()
    {
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver.ResolveAsync(default, default, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("boom"));

        Audience audience = await this.Create(resolver).ResolveAudienceAsync(RealtimeIds.NewOrganization(), Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(VisibilityMode.AssignedOnly, audience.Visibility);
        Assert.Empty(audience.AssigneeMemberIds);
    }

    [Fact]
    public async Task ResolveAudience_ResolverCancelled_PropagatesOperationCanceled()
    {
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver.ResolveAsync(default, default, default).ThrowsAsyncForAnyArgs(new OperationCanceledException());

        _ = await Assert.ThrowsAsync<OperationCanceledException>(
            () => this.Create(resolver).ResolveAudienceAsync(RealtimeIds.NewOrganization(), Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task FanOut_AllVisibility_MulticastsToOmniGroup()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        TestConnection reader = _kit.Connect(organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(organization), reader.Connection, CancellationToken.None);
        using PacketScope<RoutingSettingsChangedEvent> lease = PacketFactory<RoutingSettingsChangedEvent>.Acquire();

        await this.Create(new EveryoneAudienceResolver()).FanOutAsync(organization, Audience.Everyone, lease.Value, CancellationToken.None);

        Assert.Equal(RealtimeIds.Omnichannel(organization), Assert.Single(_kit.Broadcaster.Multicasts).Group);
        Assert.Equal([RoutingSettingsChangedEvent.StaticOpCode], reader.OpCodes);
    }

    [Fact]
    public async Task FanOut_AssignedOnly_MulticastsToManagersThenSendsToAssigneeReadersOnly()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        OrganizationId otherOrganization = RealtimeIds.NewOrganization();
        MemberId manager = RealtimeIds.NewMember();
        MemberId agent = RealtimeIds.NewMember();
        MemberId noRead = RealtimeIds.NewMember();
        TestConnection managerConnection = _kit.Connect(organization, manager, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);
        TestConnection agentConnection = _kit.Connect(organization, agent, Permissions.OmnichannelConversationRead);
        TestConnection noReadConnection = _kit.Connect(organization, noRead);
        TestConnection foreignAgent = _kit.Connect(otherOrganization, agent, Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.OmnichannelManager(organization), managerConnection.Connection, CancellationToken.None);
        Audience audience = new(VisibilityMode.AssignedOnly, new List<Guid> { manager.Value, agent.Value, noRead.Value });
        using PacketScope<RoutingSettingsChangedEvent> lease = PacketFactory<RoutingSettingsChangedEvent>.Acquire();

        await this.Create(new EveryoneAudienceResolver()).FanOutAsync(organization, audience, lease.Value, CancellationToken.None);

        Assert.Equal(RealtimeIds.OmnichannelManager(organization), Assert.Single(_kit.Broadcaster.Multicasts).Group);
        _ = Assert.Single(managerConnection.Received);
        _ = Assert.Single(agentConnection.Received);
        Assert.Empty(noReadConnection.Received);
        Assert.Empty(foreignAgent.Received);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Removal_ReportsWhetherTheAssigneesMovedWhileItWasSent(bool moved)
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId agent = RealtimeIds.NewMember();
        TestConnection connection = _kit.Connect(organization, agent, Permissions.OmnichannelConversationRead);
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        Audience sent = new(VisibilityMode.AssignedOnly, new List<Guid> { Guid.NewGuid() });
        Audience later = moved ? new(VisibilityMode.AssignedOnly, new List<Guid> { agent.Value }) : sent;
        _ = resolver.ResolveAsync(default, default, default).ReturnsForAnyArgs(sent, later);
        ConversationRealtimeNotifier notifier = new(this.Create(resolver), RealtimeFailureLog.Disabled);

        bool again = await notifier.PublishConversationRemovedAsync(organization, Guid.NewGuid(), [agent.Value], CancellationToken.None);

        Assert.Equal(moved, again);
        Assert.Equal([ConversationRemovedEvent.StaticOpCode], connection.OpCodes);
    }

    [Fact]
    public async Task Removal_ToAMemberGivenBackBeforeTheSend_IsNotSent()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId agent = RealtimeIds.NewMember();
        TestConnection connection = _kit.Connect(organization, agent, Permissions.OmnichannelConversationRead);
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver.ResolveAsync(default, default, default).ReturnsForAnyArgs(new Audience(VisibilityMode.AssignedOnly, new List<Guid> { agent.Value }));
        ConversationRealtimeNotifier notifier = new(this.Create(resolver), RealtimeFailureLog.Disabled);

        Assert.False(await notifier.PublishConversationRemovedAsync(organization, Guid.NewGuid(), [agent.Value], CancellationToken.None));
        Assert.Empty(connection.Received);
    }

    [Fact]
    public async Task Removal_UnderTheUnassignedQueue_StaysInsideTheOrganization()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        OrganizationId other = RealtimeIds.NewOrganization();
        TestConnection loses = _kit.Connect(organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        TestConnection foreign = _kit.Connect(other, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(organization), loses.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(other), foreign.Connection, CancellationToken.None);
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver.ResolveAsync(default, default, default).ReturnsForAnyArgs(new Audience(VisibilityMode.AssignedAndUnassigned, new List<Guid> { Guid.NewGuid() }));
        ConversationRealtimeNotifier notifier = new(this.Create(resolver), RealtimeFailureLog.Disabled);

        _ = await notifier.PublishConversationRemovedAsync(organization, Guid.NewGuid(), [], CancellationToken.None);

        _ = Assert.Single(loses.Received);
        Assert.Empty(foreign.Received);
    }

    [Fact]
    public async Task Removal_TheAudienceCannotBeRead_SendsNothingAndDoesNotThrow()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId agent = RealtimeIds.NewMember();
        TestConnection connection = _kit.Connect(organization, agent, Permissions.OmnichannelConversationRead);
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver.ResolveAsync(default, default, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("boom"));
        ConversationRealtimeNotifier notifier = new(this.Create(resolver), RealtimeFailureLog.Disabled);

        Assert.False(await notifier.PublishConversationRemovedAsync(organization, Guid.NewGuid(), [agent.Value], CancellationToken.None));
        Assert.Empty(connection.Received);
    }

    [Fact]
    public async Task Removal_ASlowConnection_DoesNotHoldUpTheOthers()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId slow = RealtimeIds.NewMember();
        MemberId fast = RealtimeIds.NewMember();
        TestConnection held = _kit.Connect(organization, slow, Permissions.OmnichannelConversationRead);
        TestConnection other = _kit.Connect(organization, fast, Permissions.OmnichannelConversationRead);
        TaskCompletionSource<IAsyncDisposable> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
#pragma warning disable CA2012 // NSubstitute configures the call, it does not await it.
        _ = held.Connection.Transport.AcquireSendLockAsync(default).ReturnsForAnyArgs(_ => new ValueTask<IAsyncDisposable>(gate.Task));
#pragma warning restore CA2012
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver.ResolveAsync(default, default, default).ReturnsForAnyArgs(new Audience(VisibilityMode.AssignedOnly, []));
        ConversationRealtimeNotifier notifier = new(this.Create(resolver), RealtimeFailureLog.Disabled);

        Task<bool> publishing = notifier.PublishConversationRemovedAsync(organization, Guid.NewGuid(), [slow.Value, fast.Value], CancellationToken.None);

        _ = Assert.Single(other.Received);
        Assert.False(publishing.IsCompleted);
        gate.SetResult(Substitute.For<IAsyncDisposable>());
        _ = await publishing.WaitAsync(TimeSpan.FromSeconds(30));
        _ = Assert.Single(held.Received);
    }
}
