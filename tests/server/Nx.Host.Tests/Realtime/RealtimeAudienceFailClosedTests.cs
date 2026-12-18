// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;
using Nx.Handlers.Realtime;
using NSubstitute;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class RealtimeAudienceFailClosedTests
{
    private readonly RealtimeTestKit _kit = new();

    private static ChannelMessageRecord Message(OrganizationId org, Guid conversationId)
        => new()
        {
            OrganizationId = org,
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

    private RealtimePublisher Publisher(IAudienceResolver? resolver, RecordingLogger? logger = null, TimeProvider? time = null)
        => new(RealtimeCollaborators.Create(_kit.Hub, _kit.Broadcaster, _kit.Groups, _kit.Registry, resolver, logger, time));

    [Fact]
    public async Task ManagersOnlyAudienceResolver_ReturnsAssignedOnlyWithNoAssignees()
    {
        Audience audience = await new ManagersOnlyAudienceResolver(RealtimeFailureLog.Disabled)
            .ResolveAsync(RealtimeIds.NewOrg(), Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(VisibilityMode.AssignedOnly, audience.Visibility);
        Assert.Empty(audience.AssigneeMemberIds);
    }

    [Fact]
    public async Task Publisher_NoResolver_ChannelMessage_ReachesManagersAndNotPlainReaders()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        TestConnection manager = _kit.Connect(org, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);
        TestConnection reader = _kit.Connect(org, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.OmnichannelManager(org), manager.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(org), manager.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(org), reader.Connection, CancellationToken.None);
        await using RealtimePublisher publisher = this.Publisher(null);

        await publisher.PublishChannelMessageAsync(org, Message(org, Guid.NewGuid()), CancellationToken.None);

        Assert.Equal([ChannelMessageEvent.StaticOpCode], manager.OpCodes);
        Assert.Empty(reader.Received);
    }

    [Fact]
    public async Task Publisher_NoResolver_LogsResolverMissingOnce()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        RecordingLogger logger = new();
        FakeTimeProvider time = new();
        await using RealtimePublisher publisher = this.Publisher(null, logger, time);

        await publisher.PublishChannelMessageAsync(org, Message(org, Guid.NewGuid()), CancellationToken.None);
        await publisher.PublishChannelMessageAsync(org, Message(org, Guid.NewGuid()), CancellationToken.None);

        LogEntry entry = Assert.Single(logger.Entries);
        Assert.Equal(1103, entry.EventId.Id);
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Warning, entry.Level);
        Assert.Contains("OrganizationId=" + org.Value, entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
    }

    [Fact]
    public async Task Publisher_EveryoneResolver_ChannelMessage_ReachesAllReadersOfThatOrganizationOnly()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        OrganizationId otherOrg = RealtimeIds.NewOrg();
        TestConnection reader = _kit.Connect(org, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        TestConnection foreignReader = _kit.Connect(otherOrg, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(org), reader.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(otherOrg), foreignReader.Connection, CancellationToken.None);
        await using RealtimePublisher publisher = this.Publisher(new EveryoneAudienceResolver());

        await publisher.PublishChannelMessageAsync(org, Message(org, Guid.NewGuid()), CancellationToken.None);

        Assert.Equal([ChannelMessageEvent.StaticOpCode], reader.OpCodes);
        Assert.Empty(foreignReader.Received);
    }

    [Fact]
    public async Task Publisher_AssignedOnlyResolver_ChannelMessage_ReachesManagersAndAssigneesOnly()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        OrganizationId otherOrg = RealtimeIds.NewOrg();
        MemberId manager = RealtimeIds.NewMember();
        MemberId assignee = RealtimeIds.NewMember();
        MemberId plain = RealtimeIds.NewMember();
        TestConnection managerConnection = _kit.Connect(org, manager, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);
        TestConnection assigneeConnection = _kit.Connect(org, assignee, Permissions.OmnichannelConversationRead);
        TestConnection plainConnection = _kit.Connect(org, plain, Permissions.OmnichannelConversationRead);
        TestConnection foreign = _kit.Connect(otherOrg, assignee, Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.OmnichannelManager(org), managerConnection.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(org), plainConnection.Connection, CancellationToken.None);
        Audience audience = new(VisibilityMode.AssignedOnly, new List<Guid> { assignee.Value });
        await using RealtimePublisher publisher = this.Publisher(Returning(audience));

        await publisher.PublishChannelMessageAsync(org, Message(org, Guid.NewGuid()), CancellationToken.None);

        Assert.Equal([ChannelMessageEvent.StaticOpCode], managerConnection.OpCodes);
        Assert.Equal([ChannelMessageEvent.StaticOpCode], assigneeConnection.OpCodes);
        Assert.Empty(plainConnection.Received);
        Assert.Empty(foreign.Received);
    }
}
