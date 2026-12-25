// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloAccountRuntimeBackfillTests : IAsyncDisposable
{
    private const long LiveTimestampMs = 1700000000000;

    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(15);

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IInboundEventStore _inboundEvents = Substitute.For<IInboundEventStore>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IZaloClient _client = Substitute.For<IZaloClient>();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.FromUnixTimeMilliseconds(LiveTimestampMs).AddHours(1));
    private readonly TaskCompletionSource _listenerRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ZaloRuntimeServices _services;
    private ZaloAccountRuntime? _runtime;
    private Func<Task>? _fetchGate;

    public ZaloAccountRuntimeBackfillTests()
    {
        IZaloClientFactory factory = Substitute.For<IZaloClientFactory>();
        _ = factory.Create(Arg.Any<IWebProxy?>()).Returns(_client);
        _services = new ZaloRuntimeServices(
            _accounts,
            _protector,
            factory,
            _api,
            new ZaloInboundMapper(_inboundEvents, NullLogger.Instance, TestData.Recalls()),
            _time,
            NullLogger.Instance);

        _ = _accounts.GetSessionMaterialAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(_protector.Protect(_organization, _account, TestData.Material()));
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account));
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(TestData.Session(TestData.Material()));
        _ = _inboundEvents.TryEnqueueInboundEventAsync(_organization, _account, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _ = _client.RunWithReconnectAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(_ => _listenerRelease.Task);
        this.History(Entry("h-1", 0), Entry("h-2", 1));
    }

    public async ValueTask DisposeAsync()
    {
        _ = _listenerRelease.TrySetResult();
        if (_runtime is not null)
        {
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        _protector.Dispose();
        _client.Dispose();
    }

    [Fact]
    public async Task LoginBackfill_RunsOnePass_AndInitialConnectedDoesNotRunASecond()
    {
        await this.StartAsync(backfill: true).ConfigureAwait(true);
        this.RaiseStatus(ZaloConnectionStatus.Connected);
        await this.SentinelAsync().ConfigureAwait(true);
        await this.WaitForEnqueuedAsync("h-1", "h-2").ConfigureAwait(true);

        _ = _client.Received(1).GetLastMessagesAsync(Arg.Any<ZaloSession>(), Arg.Any<string[]?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NoBackfill_WhenFlagFalse_AndOnlyInitialConnected()
    {
        await this.StartAsync(backfill: false).ConfigureAwait(true);
        this.RaiseStatus(ZaloConnectionStatus.Connected);
        await this.SentinelAsync().ConfigureAwait(true);

        _ = _client.DidNotReceiveWithAnyArgs().GetLastMessagesAsync(default!, default, default);
    }

    [Fact]
    public async Task ReconnectEdge_TriggersOnePass()
    {
        await this.StartAsync(backfill: false).ConfigureAwait(true);
        this.RaiseStatus(ZaloConnectionStatus.Disconnected);
        this.RaiseStatus(ZaloConnectionStatus.Reconnecting);
        this.RaiseStatus(ZaloConnectionStatus.Connected);
        await this.WaitForEnqueuedAsync("h-1", "h-2").ConfigureAwait(true);

        _ = _client.Received(1).GetLastMessagesAsync(Arg.Any<ZaloSession>(), Arg.Any<string[]?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SecondEdgeDuringRunningPass_Coalesces()
    {
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fetchGate = () => gate.Task;
        await this.StartAsync(backfill: false).ConfigureAwait(true);

        this.RaiseStatus(ZaloConnectionStatus.Disconnected);
        this.RaiseStatus(ZaloConnectionStatus.Connected);
        await WaitForAsync(() => this.FetchCount() == 1).ConfigureAwait(true);
        this.RaiseStatus(ZaloConnectionStatus.Disconnected);
        this.RaiseStatus(ZaloConnectionStatus.Connected);
        await this.SentinelAsync(expectedDegraded: 3).ConfigureAwait(true);
        gate.SetResult();
        await this.WaitForEnqueuedAsync("h-1", "h-2").ConfigureAwait(true);

        Assert.Equal(1, this.FetchCount());
    }

    [Fact]
    public async Task BackfilledEvents_UseTheSameEnqueuePath()
    {
        await this.StartAsync(backfill: true).ConfigureAwait(true);
        this.RaiseStatus(ZaloConnectionStatus.Connected);
        await this.WaitForEnqueuedAsync("h-1", "h-2").ConfigureAwait(true);

        foreach (string id in new[] { "h-1", "h-2" })
        {
            _ = _inboundEvents.Received(1).TryEnqueueInboundEventAsync(_organization, _account, "msg:" + id, Arg.Any<string>(), Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task Status_MappingIsUnchanged_ReconnectingIsDegraded_ConnectedIsActive()
    {
        await this.StartAsync(backfill: false).ConfigureAwait(true);
        this.RaiseStatus(ZaloConnectionStatus.Connected);
        this.RaiseStatus(ZaloConnectionStatus.Reconnecting);
        this.RaiseStatus(ZaloConnectionStatus.Connected);
        await this.SentinelAsync(expectedDegraded: 2).ConfigureAwait(true);

        _ = _accounts.Received(2).SetChannelAccountStateAsync(_organization, _account, ChannelAccountState.Degraded, "reconnecting", Arg.Any<CancellationToken>());
        _ = _accounts.Received(2).SetChannelAccountStateAsync(_organization, _account, ChannelAccountState.Active, string.Empty, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LiveMessage_AdvancesWatermark_SoBackfillSkipsIt()
    {
        this.History(Entry("h-7", 0), Entry("h-8", 1));
        await this.StartAsync(backfill: false).ConfigureAwait(true);

        await this.ReceiveLiveAsync(TestData.Message("m-7")).ConfigureAwait(true);
        this.RaiseStatus(ZaloConnectionStatus.Disconnected);
        this.RaiseStatus(ZaloConnectionStatus.Connected);
        await this.WaitForEnqueuedAsync("h-8").ConfigureAwait(true);

        _ = _inboundEvents.DidNotReceive().TryEnqueueInboundEventAsync(_organization, _account, "msg:h-7", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReconnectEdge_FetchesHistoryOfGroupSeenLive_AndFeedsStoreOnce()
    {
        _ = _client.GetGroupHistoryAsync(Arg.Any<ZaloSession>(), "thread-1", 50, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>(
            [
                ZaloBackfillPolicyTests.Entry("g-live", LiveTimestampMs, "thread-1", true),
                ZaloBackfillPolicyTests.Entry("g-new", LiveTimestampMs + 5, "thread-1", true),
            ]));
        await this.StartAsync(backfill: false).ConfigureAwait(true);

        await this.ReceiveLiveAsync(TestData.Message("g-live", ZaloThreadType.Group)).ConfigureAwait(true);
        this.RaiseStatus(ZaloConnectionStatus.Disconnected);
        this.RaiseStatus(ZaloConnectionStatus.Connected);
        await this.WaitForEnqueuedAsync("g-new").ConfigureAwait(true);

        _ = _client.Received(1).GetGroupHistoryAsync(Arg.Any<ZaloSession>(), "thread-1", 50, Arg.Any<CancellationToken>());
        _ = _inboundEvents.Received(1).TryEnqueueInboundEventAsync(_organization, _account, "msg:g-new", Arg.Any<string>(), Arg.Any<CancellationToken>());
        _ = _inboundEvents.Received(1).TryEnqueueInboundEventAsync(_organization, _account, "msg:g-live", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReconnectEdge_NeverFetchesAGroupNotSeenLive()
    {
        await this.StartAsync(backfill: false).ConfigureAwait(true);

        this.RaiseStatus(ZaloConnectionStatus.Disconnected);
        this.RaiseStatus(ZaloConnectionStatus.Connected);
        await this.WaitForEnqueuedAsync("h-1", "h-2").ConfigureAwait(true);

        _ = _client.DidNotReceiveWithAnyArgs().GetGroupHistoryAsync(default!, default!, default, default);
    }

    private static ZaloHistoryMessage Entry(string id, int offsetMs)
        => ZaloBackfillPolicyTests.Entry(id, LiveTimestampMs + offsetMs, "thread-1");

    private static async Task WaitForAsync(Func<bool> condition)
    {
        async Task Loop()
        {
            while (!condition())
            {
                await Task.Yield();
            }
        }

        await Loop().WaitAsync(s_wait).ConfigureAwait(false);
    }

    private void History(params ZaloHistoryMessage[] entries)
        => _ = _client.GetLastMessagesAsync(Arg.Any<ZaloSession>(), Arg.Any<string[]?>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                if (_fetchGate is not null)
                {
                    await _fetchGate().ConfigureAwait(false);
                }

                return (IReadOnlyList<ZaloHistoryMessage>)entries;
            });

    private async Task StartAsync(bool backfill)
    {
        _runtime = new ZaloAccountRuntime(_services, _organization, _account, backfill);
        _runtime.Start();
        await WaitForAsync(() => _client.ReceivedCalls().Any(static c => c.GetMethodInfo().Name == nameof(IZaloClient.RunWithReconnectAsync))).ConfigureAwait(false);
    }

    private void RaiseStatus(ZaloConnectionStatus status)
        => _client.StatusChanged += Raise.Event<EventHandler<ZaloSessionStatusChanged>>(_client, new ZaloSessionStatusChanged("uid-1", status, null));

    // The status reader is sequential: once the extra Reconnecting is handled, every earlier status is fully handled.
    private async Task SentinelAsync(int expectedDegraded = 1)
    {
        this.RaiseStatus(ZaloConnectionStatus.Reconnecting);
        await WaitForAsync(() => this.StateCalls(ChannelAccountState.Degraded) == expectedDegraded).ConfigureAwait(false);
    }

    // The enqueue call is visible before the runtime notes the message as live. The message reader is sequential:
    // once a second message (of another thread) is enqueued, the first one is fully handled.
    private async Task ReceiveLiveAsync(ZaloMessageEvent message)
    {
        this.RaiseMessage(message);
        this.RaiseMessage(TestData.Message("live-sentinel") with { ThreadId = "thread-sentinel" });
        await this.WaitForEnqueuedAsync(message.MsgId, "live-sentinel").ConfigureAwait(false);
    }

    private void RaiseMessage(ZaloMessageEvent message)
        => _client.MessageReceived += Raise.Event<EventHandler<ZaloMessageEvent>>(_client, message);

    private int StateCalls(ChannelAccountState state)
        => _accounts.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IChannelAccountStore.SetChannelAccountStateAsync)
            && c.GetArguments()[2] is ChannelAccountState actual && actual == state);

    private int FetchCount()
        => _client.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(IZaloClient.GetLastMessagesAsync));

    private Task WaitForEnqueuedAsync(params string[] messageIds)
        => WaitForAsync(() => messageIds.All(id => _inboundEvents.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(IInboundEventStore.TryEnqueueInboundEventAsync)
            && c.GetArguments()[2] is string key && key == "msg:" + id)));
}
