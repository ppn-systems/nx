// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Host.Omnichannel;
using Xunit;

namespace Nx.Host.Tests;

public sealed class OmnichannelEventRelayMarkerTests
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _conversation = Guid.CreateVersion7();
    private readonly IConversationMarkerStore _markers = Substitute.For<IConversationMarkerStore>();
    // One substitute for both notifiers, so that "no call" assertions cover both.
    private readonly IConversationRealtimeNotifier _realtime = Substitute.For<IConversationRealtimeNotifier, IChannelAccountRealtimeNotifier>();

    private IChannelAccountRealtimeNotifier AccountEvents => (IChannelAccountRealtimeNotifier)this._realtime;

    [Fact]
    public async Task MarkerChanged_PublishesStateOfTheConversation()
    {
        ConversationMarkerState state = new() { Pinned = true };
        _ = _markers.GetMarkerStateAsync(_organization, _conversation, Arg.Any<CancellationToken>()).Returns(state);
        await this.Relay().OnNotificationAsync(OmnichannelEventRelay.MarkerChangedChannel, this.Payload(), CancellationToken.None);
        await _realtime.Received(1).PublishConversationMarkerChangedAsync(_organization, _conversation, state, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MarkerChanged_UnknownState_PublishesNothing()
    {
        _ = _markers.GetMarkerStateAsync(_organization, _conversation, Arg.Any<CancellationToken>()).Returns((ConversationMarkerState?)null);
        await this.Relay().OnNotificationAsync(OmnichannelEventRelay.MarkerChangedChannel, this.Payload(), CancellationToken.None);
        await _realtime.DidNotReceiveWithAnyArgs().PublishConversationMarkerChangedAsync(default, default, default!, default);
    }

    [Fact]
    public async Task MarkerChanged_MalformedPayload_PublishesNothing()
    {
        await this.Relay().OnNotificationAsync(OmnichannelEventRelay.MarkerChangedChannel, "not-a-payload", CancellationToken.None);
        await this.Relay().OnNotificationAsync(OmnichannelEventRelay.MarkerChangedChannel, string.Create(CultureInfo.InvariantCulture, $"{_organization.Value}:nope"), CancellationToken.None);
        _ = await _markers.DidNotReceiveWithAnyArgs().GetMarkerStateAsync(default, default, default);
        await _realtime.DidNotReceiveWithAnyArgs().PublishConversationMarkerChangedAsync(default, default, default!, default);
    }

    [Fact]
    public async Task MarkerChanged_StoreThrows_IsSwallowed()
    {
        _ = _markers.GetMarkerStateAsync(_organization, _conversation, Arg.Any<CancellationToken>()).Returns<Task<ConversationMarkerState?>>(_ => throw new InvalidOperationException("boom"));
        await this.Relay().OnNotificationAsync(OmnichannelEventRelay.MarkerChangedChannel, this.Payload(), CancellationToken.None);
        await _realtime.DidNotReceiveWithAnyArgs().PublishConversationMarkerChangedAsync(default, default, default!, default);
    }

    [Fact]
    public void Constructor_NullMarkerStore_Throws()
        => _ = Assert.Throws<ArgumentNullException>(() => new OmnichannelEventRelay(
            Substitute.For<IChannelAccountStore>(),
            Substitute.For<IConnectorCommandStore>(),
            Substitute.For<IMessageStore>(),
            Substitute.For<IPostgresNotificationListener>(),
            this._realtime,
            this.AccountEvents,
            null!,
            Substitute.For<IInboxQueryStore>(),
            Substitute.For<IContactRealtimeNotifier>(),
            NullLogger.Instance));

    [Fact]
    public async Task ListensOnTheMarkerChangedChannel()
    {
        Assert.Equal("nx_omni_marker_changed", OmnichannelEventRelay.MarkerChangedChannel);
        Assert.NotEqual("nx_omni_marker", OmnichannelEventRelay.MarkerChangedChannel);
        IPostgresNotificationListener listener = Substitute.For<IPostgresNotificationListener>();
        string[]? channels = null;
        _ = listener
            .RunAsync(Arg.Do<IReadOnlyList<string>>(c => channels = [.. c]), Arg.Any<Func<string, string, CancellationToken, Task>>(), Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        OmnichannelEventRelay relay = new(Substitute.For<IChannelAccountStore>(), Substitute.For<IConnectorCommandStore>(), Substitute.For<IMessageStore>(), listener, _realtime, this.AccountEvents, _markers, Substitute.For<IInboxQueryStore>(), Substitute.For<IContactRealtimeNotifier>(), NullLogger.Instance);
        await relay.RunAsync(CancellationToken.None);
        Assert.NotNull(channels);
        Assert.Contains(OmnichannelEventRelay.MarkerChangedChannel, channels);
    }

    private OmnichannelEventRelay Relay()
        => new(Substitute.For<IChannelAccountStore>(), Substitute.For<IConnectorCommandStore>(), Substitute.For<IMessageStore>(), Substitute.For<IPostgresNotificationListener>(), _realtime, this.AccountEvents, _markers, Substitute.For<IInboxQueryStore>(), Substitute.For<IContactRealtimeNotifier>(), NullLogger.Instance);

    private string Payload() => string.Create(CultureInfo.InvariantCulture, $"{_organization.Value}:{_conversation}");
}
