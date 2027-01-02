// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Contacts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Contracts.Omnichannel.Polls.S2C;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Polls;
using Nx.Domain.Omnichannel.Routing;
using Nx.Handlers.Realtime;
using Nx.Handlers.Realtime.Notifiers;
using Nx.Host.Omnichannel;
using Nx.Host.Tests.Realtime;
using Nx.Infrastructure.Persistence;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Relay;

/// <summary>A changed poll and a finished read, from the database notification to the clients (no database).</summary>
public sealed class OmnichannelEventRelayPollTests
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _requester = MemberId.NewVersion7();
    private readonly Guid _conversation = Guid.CreateVersion7();
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    private readonly IChannelMessageStore _messages = Substitute.For<IChannelMessageStore>();
    // One substitute for both notifiers, so that "no call" assertions cover both.
    private readonly IConversationRealtimeNotifier _realtime = Substitute.For<IConversationRealtimeNotifier, IChannelAccountRealtimeNotifier>();
    private readonly IInboxStore _inbox = Substitute.For<IInboxStore>();
    private readonly List<string> _lines = [];

    private IChannelAccountRealtimeNotifier AccountEvents => (IChannelAccountRealtimeNotifier)_realtime;

    [Fact]
    public async Task ChangedPoll_IsPublishedAsAPollChange_AndNeverAsAMessage()
    {
        ChannelMessageRecord message = this.Stored(Poll());

        await this.NotifyPollAsync(message).ConfigureAwait(true);

        await _realtime.Received(1).PublishChannelPollChangedAsync(_organization, message, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = Assert.Single(_realtime.ReceivedCalls());
        Assert.DoesNotContain(_lines, static l => l.Contains("OPTION", StringComparison.Ordinal) || l.Contains("5550001", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARecalledOrPlainMessage_PublishesNothing(bool recalled)
    {
        ChannelMessageRecord message = this.Stored(recalled ? Poll() : null, recalled ? DateTimeOffset.UnixEpoch : null);

        await this.NotifyPollAsync(message).ConfigureAwait(true);

        Assert.Empty(_realtime.ReceivedCalls());
    }

    [Theory]
    [InlineData(ConnectorCommandState.Succeeded, "ok", ChannelPollReadOutcome.Ok)]
    [InlineData(ConnectorCommandState.Succeeded, "throttled", ChannelPollReadOutcome.Throttled)]
    [InlineData(ConnectorCommandState.Failed, "failed", ChannelPollReadOutcome.Failed)]
    [InlineData(ConnectorCommandState.Expired, "expired", ChannelPollReadOutcome.Failed)]
    public async Task FinishedRead_GoesToItsRequesterOnly(ConnectorCommandState state, string status, ChannelPollReadOutcome expected)
    {
        Guid commandId = Guid.CreateVersion7();
        _ = _commands.GetConnectorCommandAsync(_organization, commandId, Arg.Any<CancellationToken>()).Returns(new ConnectorCommandRecord
        {
            OrganizationId = _organization,
            Id = commandId,
            ChannelKind = ChannelKind.ZaloPersonal,
            Kind = ConnectorCommandKind.ReadConversationPoll,
            State = state,
            RequestedByMemberId = _requester,
            PayloadJson = $"{{\"status\":\"{status}\",\"expiresAtUnixMs\":0}}",
        });

        await this.Relay().OnNotificationAsync(
            NotificationChannels.CommandResult,
            string.Create(CultureInfo.InvariantCulture, $"{_organization.Value}:{commandId}"),
            CancellationToken.None).ConfigureAwait(true);

        await this.AccountEvents.Received(1).PublishChannelPollReadFinishedAsync(
            _organization, _requester, commandId, expected, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = Assert.Single(_realtime.ReceivedCalls());
    }

    [Fact]
    public async Task PollEvent_ReachesThoseWhoSeeTheConversation_AndNobodyElse()
    {
        RealtimeTestKit kit = new();
        OrganizationId other = RealtimeIds.NewOrganization();
        MemberId assignee = RealtimeIds.NewMember();
        TestConnection sees = kit.Connect(_organization, assignee, Permissions.OmnichannelConversationRead);
        TestConnection hidden = kit.Connect(_organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        TestConnection foreign = kit.Connect(other, assignee, Permissions.OmnichannelConversationRead);
        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver.ResolveAsync(default, default, default).ReturnsForAnyArgs(new Audience(VisibilityMode.AssignedOnly, [assignee.Value]));
        ConversationRealtimeNotifier notifier = new(
            new ConversationAudienceFanOut(kit.Broadcaster, kit.Groups, kit.Registry, resolver), RealtimeFailureLog.Disabled);

        await notifier.PublishChannelPollChangedAsync(_organization, this.Stored(Poll()), CancellationToken.None).ConfigureAwait(true);

        Assert.Equal([ChannelPollChangedEvent.StaticOpCode], sees.OpCodes);
        Assert.Empty(hidden.Received);
        Assert.Empty(foreign.Received);
    }

    [Fact]
    public async Task ChangedFriendInvite_IsPublishedAsAnInviteChangeAndASummary_NeverAsAMessage()
    {
        ChannelMessageRecord message = this.Stored(null) with { FriendInvite = new ChannelFriendInviteRecord(ChannelFriendInviteState.Waiting, ChannelFriendInviteNote.None, DateTimeOffset.UnixEpoch) };
        _ = _messages.GetMessageBySeqAsync(_organization, _conversation, 4, Arg.Any<CancellationToken>()).Returns(message);
        ConversationSummary row = new() { Conversation = new ConversationRecord { OrganizationId = _organization, Id = _conversation, ChannelAccountId = Guid.CreateVersion7(), ContactId = Guid.CreateVersion7(), ProviderThreadId = "t", State = ConversationState.Open } };
        _ = _inbox.ListConversationSummariesAsync(_organization, MemberId.Empty, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns([row]);

        await this.Relay().OnNotificationAsync(
            NotificationChannels.FriendInvite,
            string.Create(CultureInfo.InvariantCulture, $"{_organization.Value}:{_conversation}:4"),
            CancellationToken.None).ConfigureAwait(true);

        await _realtime.Received(1).PublishChannelFriendInviteChangedAsync(_organization, message, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await _realtime.Received(1).PublishConversationChangedAsync(_organization, row, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(2, _realtime.ReceivedCalls().Count());
    }

    [Fact]
    public async Task FriendInviteNotificationOfAnotherOrganization_NamingThisCard_PublishesNothing()
    {
        ChannelMessageRecord message = this.Stored(null) with { FriendInvite = new ChannelFriendInviteRecord(ChannelFriendInviteState.Waiting, ChannelFriendInviteNote.None, DateTimeOffset.UnixEpoch) };
        _ = _messages.GetMessageBySeqAsync(_organization, _conversation, 4, Arg.Any<CancellationToken>()).Returns(message);

        await this.Relay().OnNotificationAsync(
            NotificationChannels.FriendInvite,
            string.Create(CultureInfo.InvariantCulture, $"{OrganizationId.NewVersion7().Value}:{_conversation}:4"),
            CancellationToken.None).ConfigureAwait(true);

        Assert.Empty(_realtime.ReceivedCalls());
        Assert.Empty(_inbox.ReceivedCalls());
    }

    private static ChannelPollRecord Poll()
        => new() { ProviderPollId = 5_550_001, OptionTexts = ["OPTION"], OptionCounts = [1], OptionChosen = [false] };

    private ChannelMessageRecord Stored(ChannelPollRecord? poll, DateTimeOffset? recalledAt = null)
    {
        ChannelMessageRecord message = new()
        {
            OrganizationId = _organization,
            ConversationId = _conversation,
            Id = Guid.CreateVersion7(),
            Seq = 4,
            Direction = MessageDirection.Inbound,
            Body = "Ăn gì?",
            RecalledAt = recalledAt,
            Poll = poll,
        };
        _ = _messages.GetMessageBySeqAsync(_organization, _conversation, 4, Arg.Any<CancellationToken>()).Returns(message);
        return message;
    }

    private Task NotifyPollAsync(ChannelMessageRecord message)
        => this.Relay().OnNotificationAsync(
            NotificationChannels.Poll,
            string.Create(CultureInfo.InvariantCulture, $"{_organization.Value}:{message.ConversationId}:{message.Seq}"),
            CancellationToken.None);

    private OmnichannelEventRelay Relay()
    {
        ILogger logger = Substitute.For<ILogger>();
        logger.WhenForAnyArgs(static l => l.Log(default, default, default(object)!, null, null!))
            .Do(call => _lines.Add(call.Args()[2]?.ToString() + call.Args()[3]));
        return new OmnichannelEventRelay(
            Substitute.For<IChannelAccountStore>(),
            _commands,
            _messages,
            Substitute.For<IPostgresNotificationListener>(),
            _realtime,
            this.AccountEvents,
            Substitute.For<IConversationMarkerStore>(),
            _inbox,
            Substitute.For<IContactRealtimeNotifier>(),
            logger, Substitute.For<IChannelPollActionStore>());
    }
}
