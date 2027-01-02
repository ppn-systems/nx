// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Contacts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Persistence;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Relay;

/// <summary>A finished older-history fetch reaches only its requester, once, with a mapped outcome (no database).</summary>
public sealed class OmnichannelEventRelayHistoryTests
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _requester = MemberId.NewVersion7();
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    // One substitute for both notifiers, so that "no call" assertions cover both.
    private readonly IConversationRealtimeNotifier _realtime = Substitute.For<IConversationRealtimeNotifier, IChannelAccountRealtimeNotifier>();

    private IChannelAccountRealtimeNotifier AccountEvents => (IChannelAccountRealtimeNotifier)this._realtime;

    [Theory]
    [InlineData(ConnectorCommandState.Succeeded, "loaded", ConversationHistoryFetchOutcome.Loaded)]
    [InlineData(ConnectorCommandState.Succeeded, "exhausted", ConversationHistoryFetchOutcome.Exhausted)]
    [InlineData(ConnectorCommandState.Succeeded, "throttled", ConversationHistoryFetchOutcome.Throttled)]
    [InlineData(ConnectorCommandState.Failed, "failed", ConversationHistoryFetchOutcome.Failed)]
    [InlineData(ConnectorCommandState.Failed, "disabled", ConversationHistoryFetchOutcome.Failed)]
    [InlineData(ConnectorCommandState.Expired, "expired", ConversationHistoryFetchOutcome.Failed)]
    [InlineData(ConnectorCommandState.Failed, "garbage", ConversationHistoryFetchOutcome.Failed)]
    public async Task TerminalLoadOlderHistoryCommand_PublishesOneFinishedEventToTheRequester_WithMappedOutcome(
        ConnectorCommandState state,
        string status,
        ConversationHistoryFetchOutcome expected)
    {
        Guid commandId = await this.RelayAsync(ConnectorCommandKind.LoadOlderHistory, state, $"{{\"status\":\"{status}\",\"expiresAtUnixMs\":0}}").ConfigureAwait(true);

        await this.AccountEvents.Received(1).PublishConversationHistoryFetchFinishedAsync(
            this._organization, this._requester, commandId, expected, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = Assert.Single(this._realtime.ReceivedCalls());
    }

    [Theory]
    [InlineData(ConnectorCommandState.Pending)]
    [InlineData(ConnectorCommandState.Running)]
    public async Task NonTerminalCommand_PublishesNothing(ConnectorCommandState state)
    {
        _ = await this.RelayAsync(ConnectorCommandKind.LoadOlderHistory, state, "{\"status\":\"loaded\",\"expiresAtUnixMs\":0}").ConfigureAwait(true);

        Assert.Empty(this._realtime.ReceivedCalls());
    }

    [Fact]
    public async Task OtherCommandKinds_StillUseTheirOwnPaths()
    {
        _ = await this.RelayAsync(ConnectorCommandKind.BeginLogin, ConnectorCommandState.Running, "{\"status\":\"PENDING\",\"qrImageBase64\":\"abc\",\"expiresAtUnixMs\":1}", ChannelKind.ZaloPersonal).ConfigureAwait(true);
        _ = await this.RelayAsync(ConnectorCommandKind.Seen, ConnectorCommandState.Succeeded, "{\"status\":\"seen\",\"expiresAtUnixMs\":0}").ConfigureAwait(true);

        await this.AccountEvents.Received(1).PublishQrLoginUpdatedAsync(
            this._organization, this._requester, Arg.Any<QrLoginUpdate>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this.AccountEvents.DidNotReceiveWithAnyArgs().PublishConversationHistoryFetchFinishedAsync(default, default, default, default, default).ConfigureAwait(true);
    }

    private async Task<Guid> RelayAsync(ConnectorCommandKind kind, ConnectorCommandState state, string resultJson, ChannelKind channel = ChannelKind.ZaloPersonal)
    {
        Guid commandId = Guid.CreateVersion7();
        ConnectorCommandRecord command = new()
        {
            OrganizationId = this._organization,
            Id = commandId,
            ChannelKind = channel,
            Kind = kind,
            State = state,
            RequestedByMemberId = this._requester,
            PayloadJson = resultJson,
        };
        _ = this._commands.GetConnectorCommandAsync(this._organization, commandId, Arg.Any<CancellationToken>()).Returns(command);
        OmnichannelEventRelay relay = new(
            Substitute.For<IChannelAccountStore>(),
            this._commands,
            Substitute.For<IChannelMessageStore>(),
            Substitute.For<IPostgresNotificationListener>(),
            this._realtime,
            this.AccountEvents,
            Substitute.For<IConversationMarkerStore>(),
            Substitute.For<IInboxStore>(),
            Substitute.For<IContactRealtimeNotifier>(),
            NullLogger.Instance, Substitute.For<IChannelPollActionStore>());

        await relay.OnNotificationAsync(
            NotificationChannels.CommandResult,
            string.Create(CultureInfo.InvariantCulture, $"{this._organization.Value}:{commandId}"),
            CancellationToken.None).ConfigureAwait(true);
        return commandId;
    }
}
