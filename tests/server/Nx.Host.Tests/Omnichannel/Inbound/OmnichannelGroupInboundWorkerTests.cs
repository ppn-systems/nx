// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Inbound;

/// <summary>Group frames flow through the inbound worker into one group conversation, never a sender contact, never routing.</summary>
public sealed class OmnichannelGroupInboundWorkerTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private readonly OrganizationId _organization = new(Guid.CreateVersion7());
    private readonly Guid _account = Guid.CreateVersion7();

    public OmnichannelGroupInboundWorkerTests()
        => _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = _organization,
            Id = _account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        });

    [Fact]
    public async Task GroupMessage_CreatesAGroupConversation_WithSenderOnTheMessage()
    {
        using OmnichannelInboundWorker worker = this.CreateWorker(null);
        await this.EnqueueGroupAsync("m1", "u-7", "Lan", "xin chào cả nhóm").ConfigureAwait(true);

        Assert.Equal(1, await worker.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true));

        ConversationRecord conversation = Assert.Single(await _store.ListConversationsAsync(_organization, 10, CancellationToken.None).ConfigureAwait(true));
        Assert.Equal(ChannelConversationKind.Group, conversation.Kind);
        Assert.Equal(42, conversation.GroupMemberCount);
        ChannelMessageRecord message = Assert.Single(await _store.GetOlderMessagesAsync(_organization, conversation.Id, long.MaxValue, 10, CancellationToken.None).ConfigureAwait(true));
        Assert.Equal("u-7", message.SenderProviderUserId);
        Assert.Equal("Lan", message.SenderDisplayName);
    }

    [Fact]
    public async Task TwoSendersWithTheSameDisplayName_ShareOneConversationAndNoContact()
    {
        using OmnichannelInboundWorker worker = this.CreateWorker(null);
        await this.EnqueueGroupAsync("m1", "u-7", "Lan", "một").ConfigureAwait(true);
        await this.EnqueueGroupAsync("m2", "u-8", "Lan", "hai").ConfigureAwait(true);

        Assert.Equal(2, await worker.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true));

        ConversationRecord conversation = Assert.Single(await _store.ListConversationsAsync(_organization, 10, CancellationToken.None).ConfigureAwait(true));
        IReadOnlyList<ChannelMessageRecord> messages = await _store.GetOlderMessagesAsync(_organization, conversation.Id, long.MaxValue, 10, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(2, messages.Count);
        Assert.Contains(messages, m => m.SenderProviderUserId == "u-7");
        Assert.Contains(messages, m => m.SenderProviderUserId == "u-8");
        // One contact: the group itself, named by its title, never by a sender.
        ConversationSummary? summary = await _store.GetConversationSummaryAsync(_organization, MemberId.Empty, conversation.Id, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal("Nhóm bán hàng", summary!.ContactDisplayName);
    }

    [Fact]
    public async Task GroupMessage_WithPhoneInBody_DoesNotSetAContactPhone()
    {
        using OmnichannelInboundWorker worker = this.CreateWorker(null);
        await this.EnqueueGroupAsync("m1", "u-7", "Lan", "gọi em 0912345678 nhé").ConfigureAwait(true);

        _ = await worker.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Empty(_realtime.ContactChanges);
        ConversationRecord conversation = Assert.Single(await _store.ListConversationsAsync(_organization, 10, CancellationToken.None).ConfigureAwait(true));
        ConversationSummary? summary = await _store.GetConversationSummaryAsync(_organization, MemberId.Empty, conversation.Id, CancellationToken.None).ConfigureAwait(true);
        Assert.NotNull(summary);
        Assert.Null(_store.PhoneOf(_organization, conversation.ContactId));
    }

    [Fact]
    public async Task GroupMessage_IsNotRouted_ButADirectMessageIs()
    {
        IRoutingService routing = Substitute.For<IRoutingService>();
        using OmnichannelInboundWorker worker = this.CreateWorker(routing);
        await this.EnqueueGroupAsync("m1", "u-7", "Lan", "nhóm").ConfigureAwait(true);

        _ = await worker.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);
        _ = await routing.DidNotReceiveWithAnyArgs().RouteConversationAsync(default, default, default).ConfigureAwait(true);

        await this.EnqueueAsync(new InboundEventPayload(InboundEventPayload.CurrentVersion, "thread-1", "d1", ClientMessageId: "cd1", ContactName: "Khách", TimestampMs: 1_800_000_000_000, Text: "xin chào")).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);
        _ = await routing.Received(1).RouteConversationAsync(_organization, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ExistingNamedGroup_FrameWithoutMeta_KeepsItsName()
    {
        using OmnichannelInboundWorker worker = this.CreateWorker(null);
        await this.EnqueueGroupAsync("m1", "u-7", "Lan", "một").ConfigureAwait(true);
        await this.EnqueueAsync(new InboundEventPayload(InboundEventPayload.CurrentVersion, "g-1", "m2", ClientMessageId: "cm2", TimestampMs: 1_800_000_000_000, Text: "hai", IsGroup: true, SenderId: "u-8", SenderName: "Mai")).ConfigureAwait(true);

        Assert.Equal(2, await worker.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true));

        Assert.Equal("Nhóm bán hàng", await this.ContactNameAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task NewGroupWithoutMeta_DoesNotGetTheThreadIdAsName()
    {
        using OmnichannelInboundWorker worker = this.CreateWorker(null);
        await this.EnqueueAsync(new InboundEventPayload(InboundEventPayload.CurrentVersion, "g-1", "m1", ClientMessageId: "cm1", TimestampMs: 1_800_000_000_000, Text: "hai", IsGroup: true, SenderId: "u-8", SenderName: "Mai")).ConfigureAwait(true);

        _ = await worker.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);

        string name = await this.ContactNameAsync().ConfigureAwait(true);
        Assert.Equal(string.Empty, name);
        Assert.DoesNotContain("g-1", name, StringComparison.Ordinal);
    }

    private async Task<string> ContactNameAsync()
    {
        ConversationRecord conversation = Assert.Single(await _store.ListConversationsAsync(_organization, 10, CancellationToken.None).ConfigureAwait(true));
        ConversationSummary? summary = await _store.GetConversationSummaryAsync(_organization, MemberId.Empty, conversation.Id, CancellationToken.None).ConfigureAwait(true);
        return summary!.ContactDisplayName;
    }

    private Task EnqueueGroupAsync(string messageId, string uidFrom, string displayName, string body)
        => this.EnqueueAsync(new InboundEventPayload(
            InboundEventPayload.CurrentVersion, "g-1", messageId, ClientMessageId: "c" + messageId, TimestampMs: 1_800_000_000_000, Text: body,
            IsGroup: true, GroupName: "Nhóm bán hàng", GroupMemberCount: 42, SenderId: uidFrom, SenderName: displayName));

    private async Task EnqueueAsync(InboundEventPayload payload)
    {
        string json = JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.InboundEventPayload);
        Assert.True(await _store.TryEnqueueInboundEventAsync(_organization, _account, "msg:" + payload.MessageId, json).ConfigureAwait(true));
    }

    private OmnichannelInboundWorker CreateWorker(IRoutingService? routing)
        => new(
            _store,
            _store,
            _store,
            _store,
            _store,
            _store,
            new IdleListener(),
            _realtime,
            _realtime, Substitute.For<IDealRealtimeNotifier>(),
            _time,
            TimeSpan.FromMinutes(30),
            NullLogger.Instance,
            routing ?? Substitute.For<IRoutingService>(),
            new InMemoryInboxQueryStore(_store));

    private sealed class IdleListener : IPostgresNotificationListener
    {
        public Task RunAsync(
            IReadOnlyList<string> channels,
            Func<string, string, CancellationToken, Task> onNotification,
            Func<CancellationToken, Task> onConnected,
            CancellationToken ct)
            => Task.Delay(Timeout.Infinite, ct);
    }
}
