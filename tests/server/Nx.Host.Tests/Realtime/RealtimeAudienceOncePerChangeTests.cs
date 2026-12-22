// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Omnichannel.Inbound;
using Nx.Application.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Contacts.S2C;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Messages.S2C;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Omnichannel.Routing;
using Nx.Handlers.Realtime;
using Xunit;

namespace Nx.Host.Tests.Realtime;

/// <summary>One change resolves its audience once, and an audience that cannot be resolved reaches the managers only.</summary>
public sealed class RealtimeAudienceOncePerChangeTests
{
    private readonly RealtimeTestKit _kit = new();
    private readonly OrganizationId _organization = RealtimeIds.NewOrganization();
    private readonly IConversationStore _conversations = Substitute.For<IConversationStore>();
    private readonly IRoutingSettingsStore _routing = Substitute.For<IRoutingSettingsStore>();

    [Fact]
    public async Task CustomerMessage_ReadsTheAudienceOnce_ForTheMessageAndTheConversation()
    {
        (TestConnection manager, TestConnection reader) = await this.ConnectAsync().ConfigureAwait(true);
        Guid account = Guid.NewGuid();
        ConversationSummary summary = this.Summary(account);
        Guid conversationId = summary.Conversation.Id;
        this.ArrangeVisibility(account, VisibilityMode.All);
        _ = _conversations.GetConversationSummaryAsync(_organization, MemberId.Empty, conversationId, Arg.Any<CancellationToken>()).Returns(summary);
        IMessageStore messages = Substitute.For<IMessageStore>();
        _ = messages.GetMessageBySeqAsync(_organization, conversationId, 1, Arg.Any<CancellationToken>()).Returns(this.Message(conversationId));
        RealtimePublisher publisher = this.Publisher(new AudienceResolver(_conversations, _routing));
        await using ConfiguredAsyncDisposable scope = publisher.ConfigureAwait(true);
        InboundMessageFanOut fanOut = new(
            _conversations, messages, publisher, NullLogger.Instance, Substitute.For<IRoutingService>(), Substitute.For<IInboxQueryStore>());

        await fanOut.PublishCommittedAsync(
            _organization,
            new ApplyInboundResult(true, conversationId, 1, Guid.CreateVersion7(), InboundPlacement.Appended, false),
            CancellationToken.None).ConfigureAwait(true);

        Assert.Equal([ChannelMessageEvent.StaticOpCode, ConversationChangedEvent.StaticOpCode], reader.OpCodes);
        Assert.Equal([ChannelMessageEvent.StaticOpCode, ConversationChangedEvent.StaticOpCode], manager.OpCodes);
        _ = await _routing.ReceivedWithAnyArgs(1).GetSettingsAsync(default, default, default).ConfigureAwait(true);
        _ = await _conversations.DidNotReceiveWithAnyArgs().GetConversationAsync(default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task ContactChange_ReadsTheSettingsOncePerChannelAccount_AndNoConversation()
    {
        (_, TestConnection reader) = await this.ConnectAsync().ConfigureAwait(true);
        Guid open = Guid.NewGuid();
        Guid closed = Guid.NewGuid();
        this.ArrangeVisibility(open, VisibilityMode.All);
        this.ArrangeVisibility(closed, VisibilityMode.AssignedOnly);
        ConversationSummary[] rows = [this.Summary(open), this.Summary(open), this.Summary(closed)];
        RealtimePublisher publisher = this.Publisher(new AudienceResolver(_conversations, _routing));
        await using ConfiguredAsyncDisposable scope = publisher.ConfigureAwait(true);

        await publisher.PublishChannelContactChangedAsync(_organization, Contact(), rows, CancellationToken.None).ConfigureAwait(true);

        // Each of the two open conversations carries the contact and itself; the assigned-only one carries nothing.
        Assert.Equal(
            [ContactChangedEvent.StaticOpCode, ConversationChangedEvent.StaticOpCode, ContactChangedEvent.StaticOpCode, ConversationChangedEvent.StaticOpCode],
            reader.OpCodes);
        _ = await _routing.ReceivedWithAnyArgs(2).GetSettingsAsync(default, default, default).ConfigureAwait(true);
        _ = await _conversations.DidNotReceiveWithAnyArgs().GetConversationAsync(default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task ContactChange_ConversationMissingFromTheBatch_ReachesManagersOnly()
    {
        (TestConnection manager, TestConnection reader) = await this.ConnectAsync().ConfigureAwait(true);
        ConversationSummary answered = this.Summary(Guid.NewGuid());
        ConversationSummary missing = this.Summary(Guid.NewGuid());
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver
            .ResolveManyAsync(_organization, Arg.Any<IReadOnlyList<ConversationRecord>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, Audience> { [answered.Conversation.Id] = Audience.Everyone });
        RealtimePublisher publisher = this.Publisher(resolver);
        await using ConfiguredAsyncDisposable scope = publisher.ConfigureAwait(true);

        await publisher.PublishChannelContactChangedAsync(_organization, Contact(), [missing, answered], CancellationToken.None).ConfigureAwait(true);

        Assert.Equal([ContactChangedEvent.StaticOpCode, ConversationChangedEvent.StaticOpCode], reader.OpCodes);
        Assert.Equal(4, manager.OpCodes.Count);
    }

    [Fact]
    public async Task FailedBatch_ReachesManagersOnly()
    {
        (TestConnection manager, TestConnection reader) = await this.ConnectAsync().ConfigureAwait(true);
        ConversationSummary summary = this.Summary(Guid.NewGuid());
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver
            .ResolveManyAsync(_organization, Arg.Any<IReadOnlyList<ConversationRecord>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("boom"));
        RealtimePublisher publisher = this.Publisher(resolver);
        await using ConfiguredAsyncDisposable scope = publisher.ConfigureAwait(true);

        await publisher.PublishMessageAndConversationAsync(_organization, this.Message(summary.Conversation.Id), summary, CancellationToken.None).ConfigureAwait(true);
        await publisher.PublishChannelContactChangedAsync(_organization, Contact(), [summary], CancellationToken.None).ConfigureAwait(true);

        Assert.Empty(reader.Received);
        Assert.Equal(
            [ChannelMessageEvent.StaticOpCode, ConversationChangedEvent.StaticOpCode, ContactChangedEvent.StaticOpCode, ConversationChangedEvent.StaticOpCode],
            manager.OpCodes);
    }

    private static ContactProfile Contact()
        => new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "Khách",
            ProviderDisplayName = "Khách",
            Phone = string.Empty,
            PhoneSource = 0,
            UpdatedAt = DateTimeOffset.UnixEpoch,
            ConversationIds = [],
        };

    private RealtimePublisher Publisher(IAudienceResolver resolver)
        => new(RealtimeCollaborators.Create(_kit.Hub, _kit.Broadcaster, _kit.Groups, _kit.Registry, resolver));

    // A manager (assign permission) and a plain reader who is assigned to nothing.
    private async Task<(TestConnection Manager, TestConnection Reader)> ConnectAsync()
    {
        TestConnection manager = _kit.Connect(_organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);
        TestConnection reader = _kit.Connect(_organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.OmnichannelManager(_organization), manager.Connection, CancellationToken.None).ConfigureAwait(true);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(_organization), manager.Connection, CancellationToken.None).ConfigureAwait(true);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(_organization), reader.Connection, CancellationToken.None).ConfigureAwait(true);
        return (manager, reader);
    }

    private void ArrangeVisibility(Guid account, VisibilityMode visibility)
        => _ = _routing
            .GetSettingsAsync(_organization, account, Arg.Any<CancellationToken>())
            .Returns(new RoutingSettings { ChannelAccountId = account, Visibility = visibility });

    private ChannelMessageRecord Message(Guid conversationId)
        => new()
        {
            OrganizationId = _organization,
            ConversationId = conversationId,
            Id = Guid.NewGuid(),
            Direction = MessageDirection.Inbound,
        };

    private ConversationSummary Summary(Guid account)
        => new()
        {
            Conversation = new ConversationRecord
            {
                OrganizationId = _organization,
                Id = Guid.NewGuid(),
                ChannelAccountId = account,
                ContactId = Guid.NewGuid(),
                ProviderThreadId = "thread",
                State = ConversationState.Open,
            },
        };
}
