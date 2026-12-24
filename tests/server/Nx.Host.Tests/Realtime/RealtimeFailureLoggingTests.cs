// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Messages.S2C;
using Nx.Contracts.Omnichannel.QuickReplies;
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

    private static ChannelMessageRecord Message(OrganizationId organization, Guid conversationId)
        => new()
        {
            OrganizationId = organization,
            ConversationId = conversationId,
            Id = Guid.NewGuid(),
            Direction = MessageDirection.Inbound,
        };

    private static ConversationSummary Summary(OrganizationId organization, Guid conversationId)
        => new()
        {
            Conversation = new ConversationRecord
            {
                OrganizationId = organization,
                Id = conversationId,
                ChannelAccountId = Guid.NewGuid(),
                ContactId = Guid.NewGuid(),
                ProviderThreadId = "thread",
                State = ConversationState.Open,
            },
        };

    private static RealtimePublisher Over(RealtimeCollaborators collaborators) => new(collaborators);

    private RealtimeCollaborators Collaborators(IAudienceResolver? resolver = null)
        => RealtimeCollaborators.Create(_kit.Hub, _kit.Broadcaster, _kit.Groups, _kit.Registry, resolver, _logger, _time);

    private RealtimePublisher Publisher(IAudienceResolver? resolver = null)
        => new(this.Collaborators(resolver));

    [Fact]
    public async Task RoomListChanged_BroadcasterThrows_LogsWarning()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        _kit.Broadcaster.ThrowOnMulticast = true;
        await using RealtimePublisher publisher = this.Publisher();

        await publisher.PublishRoomListChangedAsync(organization, RealtimeIds.NewMember(), RoomId.NewVersion7(), RoomListChangeKind.Joined, 0, 0, 0, CancellationToken.None);

        LogEntry entry = Assert.Single(_logger.Entries);
        Assert.Equal(1101, entry.EventId.Id);
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Warning, entry.Level);
        Assert.Contains("Operation=RoomListChanged", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Timeline_BroadcasterThrows_LogsWarning()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        _kit.Broadcaster.ThrowOnMulticast = true;
        await using RealtimePublisher publisher = this.Publisher();
        MessageRecord message = RealtimeHelpers.Message(organization, RoomId.NewVersion7(), 1);

        await publisher.PublishRoomMessageCreatedAsync(organization, message, null, CancellationToken.None);

        LogEntry entry = Assert.Single(_logger.Entries);
        Assert.Equal(1101, entry.EventId.Id);
        Assert.Contains("Operation=RoomTimeline", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RoomMembersChanged_FanOutFails_LogsItsOperation_AndDoesNotThrow()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        _kit.Broadcaster.ThrowOnMulticast = true;
        await using RealtimePublisher publisher = Over(this.Collaborators());

        await publisher.PublishRoomMembersChangedAsync(organization, RoomId.NewVersion7(), null, CancellationToken.None);

        LogEntry entry = Assert.Single(_logger.Entries);
        Assert.Equal(1101, entry.EventId.Id);
        Assert.Contains("Operation=RoomMembersChanged", entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
    }

    [Fact]
    public async Task ConversationChanged_FanOutFails_LogsWarning()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        _kit.Broadcaster.ThrowOnMulticast = true;
        RealtimeCollaborators realtime = this.Collaborators(new EveryoneAudienceResolver());

        await realtime.Conversations.PublishConversationChangedAsync(organization, Summary(organization, Guid.NewGuid()), CancellationToken.None);

        LogEntry entry = Assert.Single(_logger.Entries);
        Assert.Equal(1101, entry.EventId.Id);
        Assert.Contains("Operation=ConversationChanged", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConversationHistoryFetchFinished_SendFails_LogsItsOwnOperation()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId requester = RealtimeIds.NewMember();
        TestConnection connection = _kit.Connect(organization, requester);
        connection.ThrowOnSend = true;
        RealtimeCollaborators realtime = this.Collaborators();

        await realtime.ChannelAccounts.PublishConversationHistoryFetchFinishedAsync(organization, requester, Guid.NewGuid(), default, CancellationToken.None);

        LogEntry entry = Assert.Single(_logger.Entries);
        Assert.Equal(1101, entry.EventId.Id);
        Assert.Contains("Operation=ConversationHistoryFetchFinished", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Operation=ConversationChanged", entry.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(nameof(RealtimeOperation.TagsChanged))]
    [InlineData(nameof(RealtimeOperation.QuickRepliesChanged))]
    [InlineData(nameof(RealtimeOperation.RoutingSettingsChanged))]
    [InlineData(nameof(RealtimeOperation.AgentAvailabilityChanged))]
    public async Task OmnichannelReadersSend_Fails_LogsTheCallersOperation(string operation)
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        _kit.Broadcaster.BeforeMulticast = _ => Task.FromException(new InvalidOperationException(OmnichannelNotices.Sentinel));

        await OmnichannelNotices.PublishAsync(this.Collaborators(), operation, organization, RealtimeIds.NewMember());

        this.AssertPushFailure(operation, organization);
    }

    [Theory]
    [InlineData(nameof(RealtimeOperation.QrLoginUpdated))]
    [InlineData(nameof(RealtimeOperation.ConversationHistoryFetchFinished))]
    public async Task OmnichannelMemberSend_Fails_LogsTheCallersOperation(string operation)
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        _kit.Connect(organization, member).SendError = new InvalidOperationException(OmnichannelNotices.Sentinel);

        await OmnichannelNotices.PublishAsync(this.Collaborators(), operation, organization, member);

        this.AssertPushFailure(operation, organization);
    }

    [Theory]
    [InlineData(nameof(RealtimeOperation.TagsChanged))]
    [InlineData(nameof(RealtimeOperation.QuickRepliesChanged))]
    [InlineData(nameof(RealtimeOperation.RoutingSettingsChanged))]
    [InlineData(nameof(RealtimeOperation.AgentAvailabilityChanged))]
    public async Task OmnichannelReadersSend_Cancelled_IsNotThrownAndNotLogged(string operation)
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        _kit.Broadcaster.BeforeMulticast = _ => Task.FromException(new OperationCanceledException());

        await OmnichannelNotices.PublishAsync(this.Collaborators(), operation, organization, RealtimeIds.NewMember());

        Assert.Empty(_logger.Entries);
    }

    [Theory]
    [InlineData(nameof(RealtimeOperation.QrLoginUpdated))]
    [InlineData(nameof(RealtimeOperation.ConversationHistoryFetchFinished))]
    public async Task OmnichannelMemberSend_Cancelled_IsNotThrownAndTheNextConnectionStillReceives(string operation)
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection cancelled = _kit.Connect(organization, member);
        TestConnection next = _kit.Connect(organization, member);
        cancelled.SendError = new OperationCanceledException();

        await OmnichannelNotices.PublishAsync(this.Collaborators(), operation, organization, member);

        _ = Assert.Single(next.Received);
        Assert.Empty(_logger.Entries);
    }

    private void AssertPushFailure(string operation, OrganizationId organization)
    {
        LogEntry entry = Assert.Single(_logger.Entries);
        Assert.Equal(1101, entry.EventId.Id);
        Assert.Contains("Operation=" + operation, entry.Message, StringComparison.Ordinal);
        Assert.Contains(organization.Value.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(OmnichannelNotices.Sentinel, entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
    }

    [Fact]
    public async Task AudienceResolverThrows_LogsAudienceResolutionFailed()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        Guid conversationId = Guid.NewGuid();
        TestConnection manager = _kit.Connect(organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);
        TestConnection reader = _kit.Connect(organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.OmnichannelManager(organization), manager.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(organization), reader.Connection, CancellationToken.None);
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver.ResolveAsync(default, default, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("secret-body-text"));
        RealtimeCollaborators realtime = this.Collaborators(resolver);

        await realtime.Conversations.PublishChannelMessageAsync(organization, Message(organization, conversationId), CancellationToken.None);

        LogEntry entry = Assert.Single(_logger.Entries);
        Assert.Equal(1102, entry.EventId.Id);
        Assert.Contains("ConversationId=" + conversationId, entry.Message, StringComparison.Ordinal);
        Assert.Equal([ChannelMessageEvent.StaticOpCode], manager.OpCodes);
        Assert.Empty(reader.Received);
    }

    [Fact]
    public void Failure_LogContainsOnlyIdsAndCounts()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RealtimeFailureLog failures = new(_logger, _time, TimeSpan.FromSeconds(30));

        failures.Report(RealtimeOperation.TagsChanged, organization, new InvalidOperationException("secret-body-text"));

        LogEntry entry = Assert.Single(_logger.Entries);
        Assert.Equal(1101, entry.EventId.Id);
        Assert.Contains(organization.Value.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-body-text", entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
    }

    [Fact]
    public async Task Cancellation_IsNotLogged_AndNotThrown()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver.ResolveAsync(default, default, default).ThrowsAsyncForAnyArgs(new OperationCanceledException());
        RealtimeCollaborators realtime = this.Collaborators(resolver);

        await realtime.Conversations.PublishChannelMessageAsync(organization, Message(organization, Guid.NewGuid()), CancellationToken.None);
        new RealtimeFailureLog(_logger, _time, TimeSpan.FromSeconds(30)).Report(RealtimeOperation.TagsChanged, organization, new OperationCanceledException());

        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public void RepeatedFailures_AreThrottled()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RealtimeFailureLog failures = new(_logger, _time, TimeSpan.FromSeconds(30));

        for (int i = 0; i < 100; i++)
        {
            failures.Report(RealtimeOperation.TagsChanged, organization, new InvalidOperationException("x"));
        }

        _ = Assert.Single(_logger.Entries);

        failures.Report(RealtimeOperation.ContactsChanged, organization, new InvalidOperationException("x"));
        Assert.Equal(2, _logger.Entries.Count);

        _time.Advance(TimeSpan.FromSeconds(31));
        failures.Report(RealtimeOperation.TagsChanged, organization, new InvalidOperationException("x"));

        Assert.Equal(3, _logger.Entries.Count);
        Assert.Contains("SuppressedSinceLast=99", _logger.Entries[2].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BestEffort_FailureNeverThrowsToCaller()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        _kit.Broadcaster.ThrowOnMulticast = true;
        RealtimeCollaborators realtime = this.Collaborators(new EveryoneAudienceResolver());
        await using RealtimePublisher publisher = Over(realtime);

        await publisher.PublishRoomListChangedAsync(organization, member, RoomId.NewVersion7(), RoomListChangeKind.Joined, 0, 0, 0, CancellationToken.None);
        await publisher.PublishContactsChangedAsync(organization, member, ContactsChangeKind.SnapshotChanged, Guid.NewGuid(), CancellationToken.None);
        await realtime.Conversations.PublishChannelMessageAsync(organization, Message(organization, Guid.NewGuid()), CancellationToken.None);
        await realtime.Conversations.PublishConversationChangedAsync(organization, Summary(organization, Guid.NewGuid()), CancellationToken.None);
        await realtime.Routing.PublishRoutingSettingsChangedAsync(organization, Guid.NewGuid(), CancellationToken.None);
        await realtime.Catalogs.PublishQuickRepliesChangedAsync(organization, QuickReplyScope.Organization, null, CancellationToken.None);

        Assert.NotEmpty(_logger.Entries);
    }
}
