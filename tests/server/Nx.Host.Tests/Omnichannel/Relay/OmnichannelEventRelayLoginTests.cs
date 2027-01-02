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
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Persistence;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Relay;

/// <summary>Login progress is relayed by the account-linking capability, not by a platform name (no database).</summary>
public sealed class OmnichannelEventRelayLoginTests
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    // One substitute for both notifiers, so that "no call" assertions cover both.
    private readonly IConversationRealtimeNotifier _realtime = Substitute.For<IConversationRealtimeNotifier, IChannelAccountRealtimeNotifier>();

    private IChannelAccountRealtimeNotifier AccountEvents => (IChannelAccountRealtimeNotifier)this._realtime;

    [Fact]
    public async Task RelayCommandResult_BeginLoginOnQrLinkingKind_PublishesUpdate()
    {
        await this.RelayAsync(ChannelKind.ZaloPersonal, ConnectorCommandKind.BeginLogin).ConfigureAwait(true);

        await this.AccountEvents.Received(1).PublishQrLoginUpdatedAsync(
            this._organization, Arg.Any<MemberId>(), Arg.Any<QrLoginUpdate>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task RelayCommandResult_BeginLoginOnAccessTokenKind_PublishesNothing()
    {
        await this.RelayAsync(ChannelKind.FacebookPage, ConnectorCommandKind.BeginLogin).ConfigureAwait(true);

        await this.AssertNoPublishAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task RelayCommandResult_CancelLogin_PublishesNothing()
    {
        await this.RelayAsync(ChannelKind.ZaloPersonal, ConnectorCommandKind.CancelLogin).ConfigureAwait(true);

        await this.AssertNoPublishAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task RelayCommandResult_DisconnectAccount_PublishesNothing()
    {
        await this.RelayAsync(ChannelKind.ZaloPersonal, ConnectorCommandKind.DisconnectAccount).ConfigureAwait(true);

        await this.AssertNoPublishAsync().ConfigureAwait(true);
    }

    private async Task AssertNoPublishAsync()
        => await this.AccountEvents.DidNotReceive().PublishQrLoginUpdatedAsync(
            Arg.Any<OrganizationId>(), Arg.Any<MemberId>(), Arg.Any<QrLoginUpdate>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

    private async Task RelayAsync(ChannelKind channel, ConnectorCommandKind kind)
    {
        Guid commandId = Guid.CreateVersion7();
        ConnectorCommandRecord command = new()
        {
            OrganizationId = this._organization,
            Id = commandId,
            ChannelKind = channel,
            Kind = kind,
            State = ConnectorCommandState.Running,
            RequestedByMemberId = MemberId.NewVersion7(),
            PayloadJson = "{\"status\":\"PENDING\",\"qrImageBase64\":\"abc\",\"expiresAtUnixMs\":1}",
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
    }
}
