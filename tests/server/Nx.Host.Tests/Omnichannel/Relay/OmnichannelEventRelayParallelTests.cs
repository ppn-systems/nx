// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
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
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Host.Omnichannel;
using Nx.Host.Tests.Fixtures;
using Nx.Infrastructure.Persistence;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Relay;

/// <summary>The relay works per organization in parallel, bounded, and keeps the order within one organization.</summary>
public sealed class OmnichannelEventRelayParallelTests
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(10);

    private readonly IChannelMessageStore _messages = Substitute.For<IChannelMessageStore>();
    private readonly Channel<(OrganizationId Organization, long Seq)> _started = Channel.CreateUnbounded<(OrganizationId, long)>();
    private readonly ConcurrentDictionary<(OrganizationId, long), TaskCompletionSource<ChannelMessageRecord?>> _reads = new();
    private readonly Guid _conversation = Guid.CreateVersion7();
    private readonly CapturingLogger _log = new();
    private readonly IConversationMarkerStore _markers = Substitute.For<IConversationMarkerStore>();

    public OmnichannelEventRelayParallelTests()
        => _messages
            .GetMessageBySeqAsync(default, default, default, default)
            .ReturnsForAnyArgs(call =>
            {
                (OrganizationId, long) key = (call.ArgAt<OrganizationId>(0), call.ArgAt<long>(2));
                Assert.True(_started.Writer.TryWrite(key));
                return this.Read(key).Task;
            });

    [Fact]
    public async Task BlockedOrganization_DoesNotDelayAnother_AndKeepsItsOwnOrder()
    {
        OrganizationId blocked = OrganizationId.NewVersion7();
        OrganizationId other = OrganizationId.NewVersion7();
        RunningRelay relay = this.Start();
        await using ConfiguredAsyncDisposable scope = relay.ConfigureAwait(true);

        await relay.NotifyAsync(blocked, this._conversation, 1).ConfigureAwait(true);
        await relay.NotifyAsync(blocked, this._conversation, 2).ConfigureAwait(true);
        await relay.NotifyAsync(other, this._conversation, 3).ConfigureAwait(true);

        Assert.Equal(
            new HashSet<(OrganizationId, long)> { (blocked, 1), (other, 3) },
            [await this.NextStartedAsync().ConfigureAwait(true), await this.NextStartedAsync().ConfigureAwait(true)]);
        Assert.False(_started.Reader.TryPeek(out _), "The second message of the blocked organization must wait for the first.");

        _ = this.Read((blocked, 1)).TrySetResult(null);

        Assert.Equal((blocked, 2), await this.NextStartedAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task OrganizationsBeyondTheBound_WaitForAFreeSlot()
    {
        RunningRelay relay = this.Start();
        await using ConfiguredAsyncDisposable scope = relay.ConfigureAwait(true);
        OrganizationId[] organizations = [.. Enumerable.Range(0, OmnichannelEventRelay.MaxParallelOrganizations + 1).Select(static _ => OrganizationId.NewVersion7())];
        foreach (OrganizationId organization in organizations)
        {
            await relay.NotifyAsync(organization, this._conversation, 1).ConfigureAwait(true);
        }

        List<OrganizationId> running = [];
        for (int i = 0; i < OmnichannelEventRelay.MaxParallelOrganizations; i++)
        {
            running.Add((await this.NextStartedAsync().ConfigureAwait(true)).Organization);
        }

        // A later organization starts only after a slot is free: the release below is the only way to it.
        Assert.False(_started.Reader.TryPeek(out _));
        _ = this.Read((running[0], 1)).TrySetResult(null);

        Assert.Equal(Assert.Single(organizations.Except(running)), (await this.NextStartedAsync().ConfigureAwait(true)).Organization);
    }

    [Fact]
    public async Task EqualNotifications_JoinWhileWaiting_AndRunAgainWhenTheirEqualIsRunning()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        RunningRelay relay = this.Start();
        await using ConfiguredAsyncDisposable scope = relay.ConfigureAwait(true);
        await relay.NotifyAsync(organization, this._conversation, 1).ConfigureAwait(true);
        Assert.Equal(1, (await this.NextStartedAsync().ConfigureAwait(true)).Seq);

        // 1 is running, so its equal is queued again; the second 2 and the third 1 join the waiting ones.
        foreach (long seq in (long[])[2, 2, 1, 1, 3])
        {
            await relay.NotifyAsync(organization, this._conversation, seq).ConfigureAwait(true);
        }

        _ = this.Read((organization, 2)).TrySetResult(null);
        _ = this.Read((organization, 1)).TrySetResult(null);

        List<long> later = [];
        for (int i = 0; i < 3; i++)
        {
            later.Add((await this.NextStartedAsync().ConfigureAwait(true)).Seq);
        }

        Assert.Equal([2L, 1L, 3L], later);
    }

    [Fact]
    public async Task DeliveryBacklogBeyondItsLimit_IsDropped_AndLoggedOnce()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        RunningRelay relay = this.Start();
        await using ConfiguredAsyncDisposable scope = relay.ConfigureAwait(true);
        await relay.NotifyAsync(organization, this._conversation, 0).ConfigureAwait(true);
        _ = await this.NextStartedAsync().ConfigureAwait(true);

        const int Over = 3;
        for (long seq = 1; seq <= OmnichannelEventRelay.MaxWaitingDeliveries + Over; seq++)
        {
            await relay.NotifyAsync(organization, this._conversation, seq).ConfigureAwait(true);
        }

        for (long seq = 0; seq <= OmnichannelEventRelay.MaxWaitingDeliveries; seq++)
        {
            _ = this.Read((organization, seq)).TrySetResult(null);
        }

        for (long seq = 1; seq <= OmnichannelEventRelay.MaxWaitingDeliveries; seq++)
        {
            Assert.Equal(seq, (await this.NextStartedAsync().ConfigureAwait(true)).Seq);
        }

        this.AssertOneDropLogged(organization, NotificationChannels.Delivery, Over);
    }

    [Fact]
    public async Task OtherBacklogBeyondTheSmallerLimit_IsDropped_AndLoggedOnce()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        TaskCompletionSource<ConversationMarkerState?> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Channel<Guid> read = Channel.CreateUnbounded<Guid>();
        _ = this._markers
            .GetMarkerStateAsync(default, default, default)
            .ReturnsForAnyArgs(call =>
            {
                Assert.True(read.Writer.TryWrite(call.ArgAt<Guid>(1)));
                return first.Task;
            });
        RunningRelay relay = this.Start();
        await using ConfiguredAsyncDisposable scope = relay.ConfigureAwait(true);

        const int Over = 3;
        Guid[] conversations = [.. Enumerable.Range(0, 1 + OmnichannelEventRelay.MaxWaitingPerChannel + Over).Select(static _ => Guid.CreateVersion7())];
        await relay.NotifyMarkerAsync(organization, conversations[0]).ConfigureAwait(true);
        Assert.Equal(conversations[0], await read.Reader.ReadAsync().AsTask().WaitAsync(s_timeout).ConfigureAwait(true));
        foreach (Guid conversation in conversations.Skip(1))
        {
            await relay.NotifyMarkerAsync(organization, conversation).ConfigureAwait(true);
        }

        first.SetResult(null);

        foreach (Guid conversation in conversations.Skip(1).Take(OmnichannelEventRelay.MaxWaitingPerChannel))
        {
            Assert.Equal(conversation, await read.Reader.ReadAsync().AsTask().WaitAsync(s_timeout).ConfigureAwait(true));
        }

        this.AssertOneDropLogged(organization, NotificationChannels.MarkerChanged, Over);
    }

    private void AssertOneDropLogged(OrganizationId organization, string channel, int count)
    {
        string entry = Assert.Single(this._log.Entries);
        Assert.Equal(
            string.Create(
                CultureInfo.InvariantCulture,
                $"[Warning] Omnichannel event relay dropped notifications over its limit OrganizationId={organization.Value}, Channel={channel}, Count={count}."),
            entry[(entry.IndexOf(' ', StringComparison.Ordinal) + 1)..]); // The logger puts the time first.
    }

    private TaskCompletionSource<ChannelMessageRecord?> Read((OrganizationId, long) key)
        => _reads.GetOrAdd(key, static _ => new TaskCompletionSource<ChannelMessageRecord?>(TaskCreationOptions.RunContinuationsAsynchronously));

    private async Task<(OrganizationId Organization, long Seq)> NextStartedAsync()
        => await _started.Reader.ReadAsync().AsTask().WaitAsync(s_timeout).ConfigureAwait(false);

    private RunningRelay Start()
    {
        TaskCompletionSource<Func<string, string, CancellationToken, Task>> listening = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IPostgresNotificationListener listener = Substitute.For<IPostgresNotificationListener>();
        _ = listener
            .RunAsync(default!, default!, default!, default)
            .ReturnsForAnyArgs(call =>
            {
                listening.SetResult(call.ArgAt<Func<string, string, CancellationToken, Task>>(1));
                return Task.Delay(Timeout.InfiniteTimeSpan, call.ArgAt<CancellationToken>(3));
            });
        OmnichannelEventRelay relay = new(
            Substitute.For<IChannelAccountStore>(),
            Substitute.For<IConnectorCommandStore>(),
            _messages,
            listener,
            Substitute.For<IConversationRealtimeNotifier>(),
            Substitute.For<IChannelAccountRealtimeNotifier>(),
            _markers,
            Substitute.For<IInboxStore>(),
            Substitute.For<IContactRealtimeNotifier>(),
            _log, Substitute.For<IChannelPollActionStore>(),
            new FakeTimeProvider());
        return new RunningRelay(relay, listening.Task, _reads);
    }

    private sealed class RunningRelay : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly Task<Func<string, string, CancellationToken, Task>> _notify;
        private readonly ConcurrentDictionary<(OrganizationId, long), TaskCompletionSource<ChannelMessageRecord?>> _pending;
        private readonly Task _run;

        public RunningRelay(
            OmnichannelEventRelay relay,
            Task<Func<string, string, CancellationToken, Task>> notify,
            ConcurrentDictionary<(OrganizationId, long), TaskCompletionSource<ChannelMessageRecord?>> pending)
        {
            _notify = notify;
            _pending = pending;
            _run = relay.RunAsync(_stop.Token);
        }

        public Task NotifyAsync(OrganizationId organization, Guid conversation, long seq)
            => this.SendAsync(
                NotificationChannels.Delivery,
                string.Create(CultureInfo.InvariantCulture, $"{organization.Value}:{conversation}:{seq}"));

        public Task NotifyMarkerAsync(OrganizationId organization, Guid conversation)
            => this.SendAsync(
                NotificationChannels.MarkerChanged,
                string.Create(CultureInfo.InvariantCulture, $"{organization.Value}:{conversation}"));

        // The listener awaits the callback: it must return although the read behind it is still blocked.
        private async Task SendAsync(string channel, string payload)
        {
            Func<string, string, CancellationToken, Task> callback = await _notify.WaitAsync(s_timeout).ConfigureAwait(false);
            await callback(channel, payload, _stop.Token).WaitAsync(s_timeout).ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync()
        {
            foreach (TaskCompletionSource<ChannelMessageRecord?> read in _pending.Values)
            {
                _ = read.TrySetResult(null);
            }

            await _stop.CancelAsync().ConfigureAwait(false);
            await _run.WaitAsync(s_timeout).ConfigureAwait(false);
            _stop.Dispose();
        }
    }
}
