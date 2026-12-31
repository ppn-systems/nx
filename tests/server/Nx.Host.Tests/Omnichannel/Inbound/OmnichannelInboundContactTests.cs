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
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Inbound;

/// <summary>Worker publishes <c>ContactChangedEvent</c> only when inbound processing changed the detected phone.</summary>
public sealed class OmnichannelInboundContactTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private readonly OrganizationId _organization = new(Guid.CreateVersion7());
    private readonly Guid _account = Guid.CreateVersion7();

    public OmnichannelInboundContactTests()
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
    public async Task InboundMessageWithPhone_PublishesExactlyOneContactChanged_AfterTheMessage()
    {
        using OmnichannelInboundWorker worker = this.CreateWorker();
        await this.EnqueueAsync("m1", "Xin chào, số em 0912345678 ạ", isSelf: false).ConfigureAwait(true);

        Assert.Equal(1, await worker.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true));

        _ = Assert.Single(_realtime.Messages);
        (_, ContactProfile contact, IReadOnlyList<ConversationSummary> rows) = Assert.Single(_realtime.ContactChanges);
        _ = Assert.Single(rows);
        Assert.Equal(contact.ConversationIds.Count, rows.Count);
    }

    [Fact]
    public async Task InboundMessageRepeatingTheSamePhone_PublishesNoSecondContactChanged()
    {
        using OmnichannelInboundWorker worker = this.CreateWorker();
        await this.EnqueueAsync("m1", "0912345678", isSelf: false).ConfigureAwait(true);
        await this.EnqueueAsync("m2", "lần nữa 0912345678", isSelf: false).ConfigureAwait(true);

        Assert.Equal(2, await worker.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true));

        Assert.Equal(2, _realtime.Messages.Count);
        _ = Assert.Single(_realtime.ContactChanges);
    }

    [Fact]
    public async Task InboundMessageWithoutPhoneOrFromSelf_PublishesNoContactChanged()
    {
        using OmnichannelInboundWorker worker = this.CreateWorker();
        await this.EnqueueAsync("m1", "không có số", isSelf: false).ConfigureAwait(true);
        await this.EnqueueAsync("m2", "hotline 0987654321", isSelf: true).ConfigureAwait(true);

        _ = await worker.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(2, _realtime.Messages.Count);
        Assert.Empty(_realtime.ContactChanges);
    }

    [Fact]
    public async Task InboundMessageWithPhone_WhenAgentSetThePhone_PublishesNoContactChanged()
    {
        using OmnichannelInboundWorker worker = this.CreateWorker();
        await this.EnqueueAsync("m1", "xin chào", isSelf: false).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);
        ConversationRecord conversation = Assert.Single(await _store.ListConversationsAsync(_organization, 10, CancellationToken.None).ConfigureAwait(true));
        _store.SetAgentPhone(_organization, conversation.ContactId, "0900000001");

        await this.EnqueueAsync("m2", "số khác 0912345678", isSelf: false).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Empty(_realtime.ContactChanges);
    }

    private OmnichannelInboundWorker CreateWorker()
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
            Substitute.For<IRoutingService>(),
            new InMemoryInboxQueryStore(_store));

    private async Task EnqueueAsync(string messageId, string body, bool isSelf)
    {
        string payload = JsonSerializer.Serialize(
            new InboundEventPayload(InboundEventPayload.CurrentVersion, "thread-1", messageId, ClientMessageId: "c" + messageId, ContactName: isSelf ? string.Empty : "Khách Hàng", TimestampMs: 1_800_000_000_000, IsSelf: isSelf, Text: body),
            OmnichannelPayloadJsonContext.Default.InboundEventPayload);
        Assert.True(await _store.TryEnqueueInboundEventAsync(_organization, _account, "msg:" + messageId, payload).ConfigureAwait(true));
    }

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
