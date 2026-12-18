// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Chat;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Handlers.Realtime;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class RealtimeFailureLoggingTests
{
    private readonly RealtimeTestKit _kit = new();
    private readonly RecordingLogger _logger = new();
    private readonly FakeTimeProvider _time = new();

    private static ChannelMessageRecord Message(OrganizationId org, Guid conversationId)
        => new()
        {
            OrganizationId = org,
            ConversationId = conversationId,
            Id = Guid.NewGuid(),
            Direction = MessageDirection.Inbound,
        };

    private static ConversationSummary Summary(OrganizationId org, Guid conversationId)
        => new()
        {
            Conversation = new ConversationRecord
            {
                OrganizationId = org,
                Id = conversationId,
                ChannelAccountId = Guid.NewGuid(),
                ContactId = Guid.NewGuid(),
                ProviderThreadId = "thread",
                State = ConversationState.Open,
            },
        };

    private RealtimePublisher Publisher(IAudienceResolver? resolver = null)
        => new(RealtimeCollaborators.Create(_kit.Hub, _kit.Broadcaster, _kit.Groups, _kit.Registry, resolver, _logger, _time));

    [Fact]
    public async Task RoomListChanged_BroadcasterThrows_LogsWarning()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        _kit.Broadcaster.ThrowOnMulticast = true;
        await using RealtimePublisher publisher = this.Publisher();

        await publisher.PublishRoomListChangedAsync(org, RealtimeIds.NewMember(), RoomId.NewVersion7(), RoomListChangeKind.Joined, 0, 0, 0, CancellationToken.None);

        LogEntry entry = Assert.Single(_logger.Entries);
        Assert.Equal(1101, entry.EventId.Id);
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Warning, entry.Level);
        Assert.Contains("Operation=RoomListChanged", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Timeline_BroadcasterThrows_LogsWarning()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        _kit.Broadcaster.ThrowOnMulticast = true;
        await using RealtimePublisher publisher = this.Publisher();
        MessageRecord message = RealtimeHelpers.Message(org, RoomId.NewVersion7(), 1);

        await publisher.PublishRoomMessageCreatedAsync(org, message, null, CancellationToken.None);

        LogEntry entry = Assert.Single(_logger.Entries);
        Assert.Equal(1101, entry.EventId.Id);
        Assert.Contains("Operation=RoomTimeline", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConversationChanged_FanOutFails_LogsWarning()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        _kit.Broadcaster.ThrowOnMulticast = true;
        await using RealtimePublisher publisher = this.Publisher(new EveryoneAudienceResolver());

        await publisher.PublishConversationChangedAsync(org, Summary(org, Guid.NewGuid()), CancellationToken.None);

        LogEntry entry = Assert.Single(_logger.Entries);
        Assert.Equal(1101, entry.EventId.Id);
        Assert.Contains("Operation=ConversationChanged", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AudienceResolverThrows_LogsAudienceResolutionFailed()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        Guid conversationId = Guid.NewGuid();
        TestConnection manager = _kit.Connect(org, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);
        TestConnection reader = _kit.Connect(org, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.OmnichannelManager(org), manager.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(org), reader.Connection, CancellationToken.None);
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver.ResolveAsync(default, default, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("secret-body-text"));
        await using RealtimePublisher publisher = this.Publisher(resolver);

        await publisher.PublishChannelMessageAsync(org, Message(org, conversationId), CancellationToken.None);

        LogEntry entry = Assert.Single(_logger.Entries);
        Assert.Equal(1102, entry.EventId.Id);
        Assert.Contains("ConversationId=" + conversationId, entry.Message, StringComparison.Ordinal);
        Assert.Equal([ChannelMessageEvent.StaticOpCode], manager.OpCodes);
        Assert.Empty(reader.Received);
    }

    [Fact]
    public void Failure_LogContainsOnlyIdsAndCounts()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        RealtimeFailureLog failures = new(_logger, _time, TimeSpan.FromSeconds(30));

        failures.Report(RealtimeOperation.TagsChanged, org, new InvalidOperationException("secret-body-text"));

        LogEntry entry = Assert.Single(_logger.Entries);
        Assert.Equal(1101, entry.EventId.Id);
        Assert.Contains(org.Value.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-body-text", entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
    }

    [Fact]
    public async Task Cancellation_IsNotLogged_AndNotThrown()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver.ResolveAsync(default, default, default).ThrowsAsyncForAnyArgs(new OperationCanceledException());
        await using RealtimePublisher publisher = this.Publisher(resolver);

        await publisher.PublishChannelMessageAsync(org, Message(org, Guid.NewGuid()), CancellationToken.None);
        new RealtimeFailureLog(_logger, _time, TimeSpan.FromSeconds(30)).Report(RealtimeOperation.TagsChanged, org, new OperationCanceledException());

        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public void RepeatedFailures_AreThrottled()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        RealtimeFailureLog failures = new(_logger, _time, TimeSpan.FromSeconds(30));

        for (int i = 0; i < 100; i++)
        {
            failures.Report(RealtimeOperation.TagsChanged, org, new InvalidOperationException("x"));
        }

        _ = Assert.Single(_logger.Entries);

        failures.Report(RealtimeOperation.ContactsChanged, org, new InvalidOperationException("x"));
        Assert.Equal(2, _logger.Entries.Count);

        _time.Advance(TimeSpan.FromSeconds(31));
        failures.Report(RealtimeOperation.TagsChanged, org, new InvalidOperationException("x"));

        Assert.Equal(3, _logger.Entries.Count);
        Assert.Contains("SuppressedSinceLast=99", _logger.Entries[2].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BestEffort_FailureNeverThrowsToCaller()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        MemberId member = RealtimeIds.NewMember();
        _kit.Broadcaster.ThrowOnMulticast = true;
        await using RealtimePublisher publisher = this.Publisher(new EveryoneAudienceResolver());

        await publisher.PublishRoomListChangedAsync(org, member, RoomId.NewVersion7(), RoomListChangeKind.Joined, 0, 0, 0, CancellationToken.None);
        await publisher.PublishContactsChangedAsync(org, member, ContactsChangeKind.SnapshotChanged, Guid.NewGuid(), CancellationToken.None);
        await publisher.PublishChannelMessageAsync(org, Message(org, Guid.NewGuid()), CancellationToken.None);
        await publisher.PublishConversationChangedAsync(org, Summary(org, Guid.NewGuid()), CancellationToken.None);
        await publisher.PublishRoutingSettingsChangedAsync(org, Guid.NewGuid(), CancellationToken.None);
        await publisher.PublishQuickRepliesChangedAsync(org, QuickReplyScope.Organization, null, CancellationToken.None);

        Assert.NotEmpty(_logger.Entries);
    }
}
