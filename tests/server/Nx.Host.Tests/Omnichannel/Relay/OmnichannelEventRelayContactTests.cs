// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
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
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Persistence;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Relay;

public sealed class OmnichannelEventRelayContactTests
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _contactId = Guid.CreateVersion7();
    private readonly IInboxStore _inbox = Substitute.For<IInboxStore>();
    private readonly IContactRealtimeNotifier _contacts = Substitute.For<IContactRealtimeNotifier>();

    [Fact]
    public async Task ContactNotification_PublishesTheContactOnce_WithTheRowsOfItsConversations()
    {
        Guid conversation = Guid.CreateVersion7();
        ContactProfile profile = new() { Id = _contactId, DisplayName = "x", ConversationIds = [conversation] };
        IReadOnlyList<ConversationSummary> rows = [];
        _ = _inbox.GetContactAsync(_organization, _contactId, Arg.Any<CancellationToken>()).Returns(profile);
        _ = _inbox.ListConversationSummariesAsync(_organization, MemberId.Empty, profile.ConversationIds, Arg.Any<CancellationToken>()).Returns(rows);

        await this.Relay().OnNotificationAsync(NotificationChannels.Contact, this.Payload(), CancellationToken.None);

        await _contacts.Received(1).PublishChannelContactChangedAsync(_organization, profile, rows, Arg.Any<CancellationToken>());
        _ = await _inbox.Received(1).ListConversationSummariesAsync(_organization, MemberId.Empty, profile.ConversationIds, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ContactNotification_MalformedOrUnknown_PublishesNothing()
    {
        OmnichannelEventRelay relay = this.Relay();

        await relay.OnNotificationAsync(NotificationChannels.Contact, "not-a-payload", CancellationToken.None);
        await relay.OnNotificationAsync(NotificationChannels.Contact, string.Create(CultureInfo.InvariantCulture, $"{_organization.Value}:nope"), CancellationToken.None);
        _ = await _inbox.DidNotReceiveWithAnyArgs().GetContactAsync(default, default, default);

        await relay.OnNotificationAsync(NotificationChannels.Contact, this.Payload(), CancellationToken.None);

        _ = await _inbox.Received(1).GetContactAsync(_organization, _contactId, Arg.Any<CancellationToken>());
        await _contacts.DidNotReceiveWithAnyArgs().PublishChannelContactChangedAsync(default, default!, default!, default);
    }

    [Fact]
    public async Task ContactNotification_StoreThrows_IsSwallowed()
    {
        _ = _inbox.GetContactAsync(_organization, _contactId, Arg.Any<CancellationToken>())
            .Returns<Task<ContactProfile?>>(_ => throw new InvalidOperationException("boom"));

        await this.Relay().OnNotificationAsync(NotificationChannels.Contact, this.Payload(), CancellationToken.None);

        await _contacts.DidNotReceiveWithAnyArgs().PublishChannelContactChangedAsync(default, default!, default!, default);
    }

    [Fact]
    public async Task ListensOnTheContactChannel()
    {
        IPostgresNotificationListener listener = Substitute.For<IPostgresNotificationListener>();
        string[]? channels = null;
        _ = listener
            .RunAsync(Arg.Do<IReadOnlyList<string>>(c => channels = [.. c]), Arg.Any<Func<string, string, CancellationToken, Task>>(), Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        await this.Relay(listener).RunAsync(CancellationToken.None);

        Assert.NotNull(channels);
        Assert.Contains("nx_omni_contact", channels);
    }

    private OmnichannelEventRelay Relay(IPostgresNotificationListener? listener = null)
        => new(
            Substitute.For<IChannelAccountStore>(),
            Substitute.For<IConnectorCommandStore>(),
            Substitute.For<IChannelMessageStore>(),
            listener ?? Substitute.For<IPostgresNotificationListener>(),
            Substitute.For<IConversationRealtimeNotifier>(),
            Substitute.For<IChannelAccountRealtimeNotifier>(),
            Substitute.For<IConversationMarkerStore>(),
            _inbox,
            _contacts,
            NullLogger.Instance, Substitute.For<IChannelPollActionStore>());

    private string Payload() => string.Create(CultureInfo.InvariantCulture, $"{_organization.Value}:{_contactId}");
}
