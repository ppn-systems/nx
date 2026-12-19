// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Handlers.Internal;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>Worker publishes <c>ContactChangedEvent</c> only when inbound processing changed the detected phone.</summary>
public sealed class OmnichannelInboundContactTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private readonly OrganizationId _organization = new(Guid.CreateVersion7());
    private readonly Guid _account = Guid.CreateVersion7();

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

    [Fact]
    public void ConversationWire_CarriesHasPhoneWaitingSinceAndLastOutbound()
    {
        DateTimeOffset waiting = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);
        DateTimeOffset outbound = new(2026, 12, 18, 8, 30, 0, TimeSpan.Zero);
        ConversationSummary summary = new()
        {
            Conversation = new ConversationRecord
            {
                OrganizationId = _organization,
                Id = Guid.CreateVersion7(),
                ChannelAccountId = _account,
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "t",
                State = ConversationState.Open,
                WaitingSince = waiting,
            },
            ContactDisplayName = "Khách",
            HasPhone = true,
            LastOutboundAt = outbound,
        };

        ConversationWire single = OmnichannelWireMapper.ToWire(summary);
        ConversationWire listed = Assert.Single(OmnichannelWireMapper.ToWire([summary]));
        ConversationWire group = OmnichannelWireMapper.ToGroupEventWire(summary);

        foreach (ConversationWire wire in new[] { single, listed, group })
        {
            Assert.True(wire.HasPhone);
            Assert.Equal(waiting.ToUnixTimeMilliseconds(), wire.WaitingSinceUnixMs);
            Assert.Equal(outbound.ToUnixTimeMilliseconds(), wire.LastOutboundAtUnixMs);
        }
    }

    [Fact]
    public void ConversationWire_ZeroValuesWhenSourceIsNull()
    {
        ConversationSummary summary = new()
        {
            Conversation = new ConversationRecord
            {
                OrganizationId = _organization,
                Id = Guid.CreateVersion7(),
                ChannelAccountId = _account,
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "t",
                State = ConversationState.Open,
            },
            ContactDisplayName = "Khách",
        };

        foreach (ConversationWire wire in new[] { OmnichannelWireMapper.ToWire(summary), OmnichannelWireMapper.ToGroupEventWire(summary) })
        {
            Assert.False(wire.HasPhone);
            Assert.Equal(0L, wire.WaitingSinceUnixMs);
            Assert.Equal(0L, wire.LastOutboundAtUnixMs);
        }
    }

    private OmnichannelInboundWorker CreateWorker()
        => new(
            _store,
            _store,
            _store,
            _store,
            _store,
            _store,
            _store,
            new IdleListener(),
            _realtime,
            _time,
            TimeSpan.FromMinutes(30),
            NullLogger.Instance,
            routing: null,
            inbox: new InMemoryInboxQueryStore(_store));

    private async Task EnqueueAsync(string messageId, string body, bool isSelf)
    {
        string payload = JsonSerializer.Serialize(
            new ZaloInboundPayload(1, "thread-1", "uid-1", "Khách Hàng", messageId, "c" + messageId, "chat.text", 1_800_000_000_000, isSelf, body, []),
            OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);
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
