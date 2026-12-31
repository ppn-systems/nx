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
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Inbound;

/// <summary>The conversation event the worker publishes carries the kept name, not the thread id a nameless message came with.</summary>
public sealed class OmnichannelInboundContactNameTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private readonly OrganizationId _organization = new(Guid.CreateVersion7());
    private readonly Guid _account = Guid.CreateVersion7();

    public OmnichannelInboundContactNameTests()
        => _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = _organization,
            Id = _account,
            Kind = ChannelKind.FacebookPage,
            DisplayName = "Fanpage",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        });

    [Fact]
    public async Task NamelessMessageAndOwnMessage_PublishTheKeptName()
    {
        using OmnichannelInboundWorker worker = this.CreateWorker();
        await this.EnqueueAsync("m1", name: "Lan", isSelf: false).ConfigureAwait(true);
        await this.EnqueueAsync("m2", name: string.Empty, isSelf: false).ConfigureAwait(true);
        await this.EnqueueAsync("m3", name: "Cửa hàng", isSelf: true).ConfigureAwait(true);

        Assert.Equal(3, await worker.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true));

        Assert.Equal(3, _realtime.Conversations.Count);
        Assert.All(_realtime.Conversations, static c => Assert.Equal("Lan", c.Conversation.ContactDisplayName));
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

    private async Task EnqueueAsync(string messageId, string name, bool isSelf)
    {
        string payload = JsonSerializer.Serialize(
            new InboundEventPayload(InboundEventPayload.CurrentVersion, "24000000000000001", messageId, ContactName: name, TimestampMs: 1_800_000_000_000, IsSelf: isSelf, Text: "xin chào"),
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
