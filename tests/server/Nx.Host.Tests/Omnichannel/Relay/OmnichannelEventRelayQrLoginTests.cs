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
using Nx.Contracts.Omnichannel.Linking;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Persistence;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Relay;

public sealed class OmnichannelEventRelayQrLoginTests
{
    [Theory]
    [InlineData("proxy_unavailable", QrLoginFailure.ProxyUnavailable)]
    [InlineData("provider_unreachable", QrLoginFailure.ProviderUnreachable)]
    [InlineData("provider_refused", QrLoginFailure.ProviderRefused)]
    [InlineData("material_missing", QrLoginFailure.SessionNotConfirmed)]
    [InlineData("login_failed", QrLoginFailure.SessionNotConfirmed)]
    [InlineData("listener_unavailable", QrLoginFailure.StartingLater)]
    [InlineData("account_not_found", QrLoginFailure.AccountGone)]
    [InlineData("stopped", QrLoginFailure.Interrupted)]
    [InlineData("internal_error", QrLoginFailure.None)]
    [InlineData("a_reason_of_a_later_connector", QrLoginFailure.None)]
    [InlineData(null, QrLoginFailure.None)]
    public async Task FailedLogin_TellsTheRequesterWhy(string? reason, QrLoginFailure expected)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        ConnectorCommandRecord command = new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            Kind = ConnectorCommandKind.BeginLogin,
            State = ConnectorCommandState.Failed,
            RequestedByMemberId = MemberId.NewVersion7(),
            PayloadJson = reason is null ? "{\"status\":\"failed\"}" : "{\"status\":\"failed\",\"reason\":\"" + reason + "\"}",
        };
        IConnectorCommandStore commands = Substitute.For<IConnectorCommandStore>();
        _ = commands.GetConnectorCommandAsync(organization, command.Id, Arg.Any<CancellationToken>()).Returns(command);
        IChannelAccountRealtimeNotifier events = Substitute.For<IChannelAccountRealtimeNotifier>();
        OmnichannelEventRelay relay = new(
            Substitute.For<IChannelAccountStore>(),
            commands,
            Substitute.For<IChannelMessageStore>(),
            Substitute.For<IPostgresNotificationListener>(),
            Substitute.For<IConversationRealtimeNotifier>(),
            events,
            Substitute.For<IConversationMarkerStore>(),
            Substitute.For<IInboxStore>(),
            Substitute.For<IContactRealtimeNotifier>(),
            NullLogger.Instance, Substitute.For<IChannelPollActionStore>());

        await relay.OnNotificationAsync(NotificationChannels.CommandResult, string.Create(CultureInfo.InvariantCulture, $"{organization.Value}:{command.Id}"), CancellationToken.None);

        await events.Received(1).PublishQrLoginUpdatedAsync(
            organization,
            command.RequestedByMemberId,
            Arg.Is<QrLoginUpdate>(u => u.LoginId == command.Id && u.Progress == QrLoginStatus.Failed && u.Failure == expected),
            Arg.Any<CancellationToken>());
    }
}
