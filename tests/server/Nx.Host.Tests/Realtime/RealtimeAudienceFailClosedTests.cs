// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Messages.S2C;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Routing;
using Nx.Handlers.Realtime;
using NSubstitute;
using Nx.Handlers.Realtime.Notifiers;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class RealtimeAudienceFailClosedTests
{
    private readonly RealtimeTestKit _kit = new();

    private static ChannelMessageRecord Message(OrganizationId organization, Guid conversationId)
        => new()
        {
            OrganizationId = organization,
            ConversationId = conversationId,
            Id = Guid.NewGuid(),
            Direction = MessageDirection.Inbound,
        };

    private static IAudienceResolver Returning(Audience audience)
    {
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver.ResolveAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(audience));
        return resolver;
    }

    private RealtimeCollaborators Collaborators(IAudienceResolver? resolver, RecordingLogger? logger = null, TimeProvider? time = null)
        => RealtimeCollaborators.Create(_kit.Hub, _kit.Broadcaster, _kit.Groups, _kit.Registry, resolver, logger, time);

    [Fact]
    public async Task ManagersOnlyAudienceResolver_ReturnsAssignedOnlyWithNoAssignees()
    {
        Audience audience = await new ManagersOnlyAudienceResolver(RealtimeFailureLog.Disabled)
            .ResolveAsync(RealtimeIds.NewOrganization(), Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(VisibilityMode.AssignedOnly, audience.Visibility);
        Assert.Empty(audience.AssigneeMemberIds);
    }

    [Fact]
    public async Task Publisher_NoResolver_ChannelMessage_ReachesManagersAndNotPlainReaders()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        TestConnection manager = _kit.Connect(organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);
        TestConnection reader = _kit.Connect(organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.OmnichannelManager(organization), manager.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(organization), manager.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(organization), reader.Connection, CancellationToken.None);
        RealtimeCollaborators realtime = this.Collaborators(null);

        await realtime.Conversations.PublishChannelMessageAsync(organization, Message(organization, Guid.NewGuid()), CancellationToken.None);

        Assert.Equal([ChannelMessageEvent.StaticOpCode], manager.OpCodes);
        Assert.Empty(reader.Received);
    }

    [Fact]
    public async Task Publisher_NoResolver_LogsResolverMissingOnce()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RecordingLogger logger = new();
        FakeTimeProvider time = new();
        RealtimeCollaborators realtime = this.Collaborators(null, logger, time);

        await realtime.Conversations.PublishChannelMessageAsync(organization, Message(organization, Guid.NewGuid()), CancellationToken.None);
        await realtime.Conversations.PublishChannelMessageAsync(organization, Message(organization, Guid.NewGuid()), CancellationToken.None);

        LogEntry entry = Assert.Single(logger.Entries);
        Assert.Equal(1103, entry.EventId.Id);
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Warning, entry.Level);
        Assert.Contains("OrganizationId=" + organization.Value, entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
    }

    [Fact]
    public async Task Publisher_EveryoneResolver_ChannelMessage_ReachesAllReadersOfThatOrganizationOnly()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        OrganizationId otherOrganization = RealtimeIds.NewOrganization();
        TestConnection reader = _kit.Connect(organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        TestConnection foreignReader = _kit.Connect(otherOrganization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(organization), reader.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(otherOrganization), foreignReader.Connection, CancellationToken.None);
        RealtimeCollaborators realtime = this.Collaborators(new EveryoneAudienceResolver());

        await realtime.Conversations.PublishChannelMessageAsync(organization, Message(organization, Guid.NewGuid()), CancellationToken.None);

        Assert.Equal([ChannelMessageEvent.StaticOpCode], reader.OpCodes);
        Assert.Empty(foreignReader.Received);
    }

    [Fact]
    public async Task Publisher_AssignedOnlyResolver_ChannelMessage_ReachesManagersAndAssigneesOnly()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        OrganizationId otherOrganization = RealtimeIds.NewOrganization();
        MemberId manager = RealtimeIds.NewMember();
        MemberId assignee = RealtimeIds.NewMember();
        MemberId plain = RealtimeIds.NewMember();
        TestConnection managerConnection = _kit.Connect(organization, manager, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);
        TestConnection assigneeConnection = _kit.Connect(organization, assignee, Permissions.OmnichannelConversationRead);
        TestConnection plainConnection = _kit.Connect(organization, plain, Permissions.OmnichannelConversationRead);
        TestConnection foreign = _kit.Connect(otherOrganization, assignee, Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.OmnichannelManager(organization), managerConnection.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(organization), plainConnection.Connection, CancellationToken.None);
        Audience audience = new(VisibilityMode.AssignedOnly, new List<Guid> { assignee.Value });
        RealtimeCollaborators realtime = this.Collaborators(Returning(audience));

        await realtime.Conversations.PublishChannelMessageAsync(organization, Message(organization, Guid.NewGuid()), CancellationToken.None);

        Assert.Equal([ChannelMessageEvent.StaticOpCode], managerConnection.OpCodes);
        Assert.Equal([ChannelMessageEvent.StaticOpCode], assigneeConnection.OpCodes);
        Assert.Empty(plainConnection.Received);
        Assert.Empty(foreign.Received);
    }
}
