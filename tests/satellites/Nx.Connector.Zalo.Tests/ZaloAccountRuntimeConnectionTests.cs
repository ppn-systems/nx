// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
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
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

/// <summary>An account is active only while its listener reports so, and a listener that says nothing is not waited for.</summary>
public sealed class ZaloAccountRuntimeConnectionTests : IAsyncDisposable
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(15);

    // The longest the library is silent while it works: its longest wait and the three requests of a login.
    private static readonly TimeSpan s_librarySilence = TimeSpan.FromSeconds(61.5 + 100 + 100 + 100);

    private static readonly TimeSpan s_limit = TimeSpan.FromMinutes(7);

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IZaloClient _client = Substitute.For<IZaloClient>();
    private readonly IZaloLeaseManager _leases = Substitute.For<IZaloLeaseManager>();
    private readonly FakeTimeProvider _time = new();
    private readonly ConcurrentQueue<(ChannelAccountState State, string Reason)> _states = new();
    private readonly TaskCompletionSource<CancellationToken> _listening = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _deafListener = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ZaloRuntimeServices _services;
    private readonly ZaloRuntimeRegistry _registry;
    private ZaloAccountRuntime? _runtime;
    private readonly CapturingLogger _log = new();
    private readonly ConcurrentQueue<TimeSpan> _timeouts = new();
    private bool _ignoresCancellation;
    private bool _reportsItsStop;

    public ZaloAccountRuntimeConnectionTests()
    {
        IZaloClientFactory factory = Substitute.For<IZaloClientFactory>();
        _ = factory.Create(Arg.Any<IWebProxy?>()).Returns(_client);
        factory.When(f => f.LimitSilence(_client, Arg.Any<TimeSpan>())).Do(call => _timeouts.Enqueue(call.ArgAt<TimeSpan>(1)));
        _services = new ZaloRuntimeServices(
            _accounts,
            _protector,
            factory,
            _api,
            new ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()),
            _time,
            _log)
        {
            CallTimeout = TimeSpan.FromDays(2),
        };
        _registry = new ZaloRuntimeRegistry(_services, _leases, 10);

        _ = _accounts.GetSessionMaterialAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(_protector.Protect(_organization, _account, TestData.Material()));
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account));
        _ = _accounts.SetChannelAccountStateAsync(_organization, _account, Arg.Any<ChannelAccountState>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _states.Enqueue((call.ArgAt<ChannelAccountState>(2), call.ArgAt<string>(3)));
                return Task.CompletedTask;
            });
        _ = _leases.TryAcquireAsync("uid-1", Arg.Any<CancellationToken>()).Returns(true);
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(TestData.Session(TestData.Material()));
        _ = _client.GetLastMessagesAsync(Arg.Any<ZaloSession>(), Arg.Any<string[]?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]));
        _ = _client.RunWithReconnectAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                CancellationToken stop = call.Arg<CancellationToken>();
                _ = _listening.TrySetResult(stop);
                if (_reportsItsStop)
                {
                    _ = stop.Register(() => this.Raise(ZaloConnectionStatus.Disconnected));
                }

                return _ignoresCancellation ? _deafListener.Task : Task.Delay(Timeout.InfiniteTimeSpan, stop);
            });
    }

    public async ValueTask DisposeAsync()
    {
        _ = _deafListener.TrySetResult();
        if (_runtime is not null)
        {
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        await _registry.StopAllAsync(s_wait).ConfigureAwait(false);
        _registry.Dispose();
        _protector.Dispose();
        _client.Dispose();
    }

    [Fact]
    public async Task ListenerStarted_IsNotActive_UntilItReportsConnected()
    {
        _ = await this.StartAsync().ConfigureAwait(true);

        // The status reader is sequential: once this is stored, anything queued before it is stored too.
        this.Raise(ZaloConnectionStatus.Reconnecting);
        await WaitForAsync(() => _states.Any(static s => s.State == ChannelAccountState.Degraded)).ConfigureAwait(true);
        Assert.DoesNotContain(_states, static s => s.State == ChannelAccountState.Active);
        Assert.False(_runtime!.CanSend);

        this.Raise(ZaloConnectionStatus.Connected);
        await WaitForAsync(() => _runtime.CanSend).ConfigureAwait(true);
        Assert.Equal((ChannelAccountState.Active, string.Empty), _states.Last());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FirstConnection_FetchesHistoryOnce_AfterTheLibraryReportedReconnecting(bool backfill)
    {
        _ = await this.StartAsync(backfill).ConfigureAwait(true);
        Assert.Equal(0, this.Fetches());

        this.Raise(ZaloConnectionStatus.Reconnecting);
        this.Raise(ZaloConnectionStatus.Connected);
        await WaitForAsync(() => this.Fetches() == 1).ConfigureAwait(true);
        this.Raise(ZaloConnectionStatus.Connected);
        this.Raise(ZaloConnectionStatus.Reconnecting);
        await WaitForAsync(() => _states.Count(static s => s.State == ChannelAccountState.Degraded) == 2).ConfigureAwait(true);

        Assert.Equal(1, this.Fetches());
    }

    [Theory]
    [InlineData(ZaloConnectionStatus.Reconnecting)]
    [InlineData(ZaloConnectionStatus.Disconnected)]
    public async Task ConnectionLost_AndThenSilence_EndsTheRunAsAFault(ZaloConnectionStatus lost)
    {
        CancellationToken listener = await this.StartAsync().ConfigureAwait(true);
        this.Raise(ZaloConnectionStatus.Connected);
        this.Raise(lost);

        _time.Advance(s_limit);
        await _runtime!.Completion.WaitAsync(s_wait).ConfigureAwait(true);

        Assert.True(listener.IsCancellationRequested);
        Assert.Equal((ChannelAccountState.Degraded, "listener_failed"), _states.Last());
    }

    [Fact]
    public async Task AttemptsThatReportProgress_AreNotEnded()
    {
        CancellationToken listener = await this.StartAsync().ConfigureAwait(true);

        for (int attempt = 0; attempt < 5; attempt++)
        {
            _time.Advance(s_librarySilence);
            this.Raise(ZaloConnectionStatus.Reconnecting);
            _time.Advance(s_librarySilence);
            this.Raise(ZaloConnectionStatus.Disconnected);
        }

        Assert.False(listener.IsCancellationRequested);
        Assert.False(_runtime!.Completion.IsCompleted);
    }

    [Fact]
    public async Task LostConnection_IsLoggedOnce_WithHowLongItLasted()
    {
        _ = await this.StartAsync().ConfigureAwait(true);
        this.Raise(ZaloConnectionStatus.Connected);
        _time.Advance(TimeSpan.FromSeconds(200));
        this.Raise(ZaloConnectionStatus.Disconnected);
        _time.Advance(TimeSpan.FromSeconds(1));
        this.Raise(ZaloConnectionStatus.Disconnected);
        this.Raise(ZaloConnectionStatus.Reconnecting);
        this.Raise(ZaloConnectionStatus.Reconnecting);
        _time.Advance(TimeSpan.FromSeconds(5));
        this.Raise(ZaloConnectionStatus.Connected);
        _time.Advance(TimeSpan.FromSeconds(40));
        this.Raise(ZaloConnectionStatus.Connected);
        _time.Advance(TimeSpan.FromSeconds(2));
        this.Raise(ZaloConnectionStatus.Reconnecting);
        await WaitForAsync(() => this.LossLines().Length == 2).ConfigureAwait(true);

        Assert.Equal(
            [
                $"Account {_account} lost its connection after 200 s (loss 1 of this run).",
                $"Account {_account} lost its connection after 42 s (loss 2 of this run).",
            ],
            this.LossLines());
    }

    // The state write of the first status is held while the connection lasts and is lost.
    [Fact]
    public async Task LostConnection_IsMeasuredWhenReported_NotWhenTheStateIsWritten()
    {
        TaskCompletionSource write = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _accounts.SetChannelAccountStateAsync(_organization, _account, ChannelAccountState.Active, string.Empty, Arg.Any<CancellationToken>())
            .Returns(write.Task);
        _ = await this.StartAsync().ConfigureAwait(true);

        this.Raise(ZaloConnectionStatus.Connected);
        _time.Advance(TimeSpan.FromSeconds(30));
        this.Raise(ZaloConnectionStatus.Disconnected);
        _time.Advance(TimeSpan.FromSeconds(90));
        write.SetResult();
        await WaitForAsync(() => this.LossLines().Length == 1).ConfigureAwait(true);

        Assert.Equal($"Account {_account} lost its connection after 30 s (loss 1 of this run).", this.LossLines()[0]);
    }

    [Fact]
    public async Task NeverConnected_LogsNoLoss()
    {
        _ = await this.StartAsync().ConfigureAwait(true);

        this.Raise(ZaloConnectionStatus.Disconnected);
        this.Raise(ZaloConnectionStatus.Reconnecting);
        await _runtime!.StopAsync().ConfigureAwait(true);

        Assert.Empty(this.LossLines());
    }

    [Fact]
    public async Task NormalStop_LogsNoLoss()
    {
        _reportsItsStop = true;
        CancellationToken listener = await this.StartAsync().ConfigureAwait(true);
        this.Raise(ZaloConnectionStatus.Connected);
        await WaitForAsync(() => _runtime!.CanSend).ConfigureAwait(true);

        await _runtime!.StopAsync().ConfigureAwait(true);

        Assert.True(listener.IsCancellationRequested);
        Assert.Empty(this.LossLines());
    }

    [Theory]
    [InlineData(ZaloConnectionStatus.SessionExpired)]
    [InlineData(ZaloConnectionStatus.DuplicateConnection)]
    public async Task TerminalStatus_LogsNoLoss(ZaloConnectionStatus terminal)
    {
        _ = await this.StartAsync().ConfigureAwait(true);
        this.Raise(ZaloConnectionStatus.Connected);

        this.Raise(terminal);
        this.Raise(ZaloConnectionStatus.Disconnected);
        await _runtime!.Completion.WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Empty(this.LossLines());
    }

    [Fact]
    public async Task ShortConnections_GetALongerSilenceTimeoutEachTime_BeforeTheNextConnect()
    {
        _ = await this.StartAsync().ConfigureAwait(true);
        List<TimeSpan> given = [.. _timeouts];

        for (int loss = 0; loss < 5; loss++)
        {
            this.Raise(ZaloConnectionStatus.Connected);
            _time.Advance(_timeouts.Last() + TimeSpan.FromSeconds(100));
            this.Raise(ZaloConnectionStatus.Disconnected);
            given.Add(_timeouts.Last());
        }

        Assert.Equal(Minutes(3, 6, 12, 24, 30, 30), given);
        Assert.Equal(Minutes(3, 6, 12, 24, 30, 30), _timeouts);
    }

    // Longer than twice the first timeouts: something arrived after the first syncs, which says nothing about health.
    [Fact]
    public async Task ConnectionsOfAFewMinutes_KeepTheTimeoutClimbing()
    {
        _ = await this.StartAsync().ConfigureAwait(true);

        for (int loss = 0; loss < 6; loss++)
        {
            this.Lose(after: TimeSpan.FromSeconds(400));
        }

        Assert.Equal(Minutes(3, 6, 12, 24, 30, 30, 30), _timeouts);
    }

    [Fact]
    public async Task LongerThanTwiceTheLargestTimeout_ButUnderTwoHours_StaysAtTheLargest()
    {
        _ = await this.StartAsync().ConfigureAwait(true);
        for (int loss = 0; loss < 4; loss++)
        {
            this.Lose(after: TimeSpan.FromMinutes(5));
        }

        this.Lose(after: TimeSpan.FromMinutes(61));

        Assert.Equal(Minutes(3, 6, 12, 24, 30, 30), _timeouts);
    }

    [Fact]
    public async Task OnlyAConnectionOfMoreThanTwoHours_SetsTheTimeoutBack()
    {
        _ = await this.StartAsync().ConfigureAwait(true);

        this.Lose(after: TimeSpan.FromHours(2));
        this.Lose(after: TimeSpan.FromHours(2) + TimeSpan.FromSeconds(1));

        Assert.Equal(Minutes(3, 6, 3), _timeouts);
    }

    [Fact]
    public async Task SilenceTimeout_OutlivesTheRuntime()
    {
        ZaloRestartState restart = new();
        _runtime = new ZaloAccountRuntime(_services, _organization, _account, false, restart);
        _runtime.Start();
        _ = await _listening.Task.WaitAsync(s_wait).ConfigureAwait(true);
        this.Lose(after: TimeSpan.FromMinutes(5));
        await _runtime.DisposeAsync().ConfigureAwait(true);

        _runtime = new ZaloAccountRuntime(_services, _organization, _account, false, restart);
        _runtime.Start();
        await WaitForAsync(() => _timeouts.Count == 3).ConfigureAwait(true);

        Assert.Equal(Minutes(3, 6, 6), _timeouts);
    }

    [Fact]
    public async Task StartByAPerson_SetsTheSilenceTimeoutBack()
    {
        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        _ = await _listening.Task.WaitAsync(s_wait).ConfigureAwait(true);
        this.Lose(after: TimeSpan.FromMinutes(5));

        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await WaitForAsync(() => _timeouts.Count == 3).ConfigureAwait(true);

        Assert.Equal(Minutes(3, 6, 3), _timeouts);
    }

    [Fact]
    public void Factory_SetsTheSilenceTimeoutOfARealClient()
    {
        ZaloClientFactory factory = new();
        using ZaloWebClient client = (ZaloWebClient)factory.Create(null);
        Assert.Equal(ZaloRestartState.FirstSilenceTimeout, client.SilenceTimeout);

        factory.LimitSilence(client, TimeSpan.FromMinutes(17));

        Assert.Equal(TimeSpan.FromMinutes(17), client.SilenceTimeout);
    }

    // A run ended by the limit must not count as healthy, or the restart delay would never grow.
    [Fact]
    public void SilenceLimit_IsBelowTheStableRun()
        => Assert.True(ZaloAccountRuntime.SilenceLimit < ZaloRestartState.StableRun);

    [Fact]
    public async Task ConnectedAndSilentForADay_KeepsRunning()
    {
        CancellationToken listener = await this.StartAsync().ConfigureAwait(true);
        this.Raise(ZaloConnectionStatus.Connected);
        await WaitForAsync(() => _runtime!.CanSend).ConfigureAwait(true);

        _time.Advance(TimeSpan.FromDays(1));

        Assert.False(listener.IsCancellationRequested);
        Assert.False(_runtime!.Completion.IsCompleted);
        Assert.True(_runtime.CanSend);
    }

    [Fact]
    public async Task SessionExpiredJustBeforeTheLimit_NeedsRelogin()
    {
        _ = await this.StartAsync().ConfigureAwait(true);

        _time.Advance(s_limit - TimeSpan.FromSeconds(1));
        this.Raise(ZaloConnectionStatus.SessionExpired);
        _time.Advance(TimeSpan.FromSeconds(1));
        await _runtime!.Completion.WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Equal([(ChannelAccountState.NeedsRelogin, "session_expired")], _states);
    }

    [Fact]
    public async Task ListenerThatIgnoresTheLimit_GetsNoSecondListenerUntilItEnds()
    {
        _ignoresCancellation = true;
        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        CancellationToken listener = await _listening.Task.WaitAsync(s_wait).ConfigureAwait(true);

        _time.Advance(s_limit);
        Assert.True(listener.IsCancellationRequested);
        await WaitForAsync(() =>
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            // Not IsManaged: the registry drops the entry a moment before it marks the listener as draining.
            return _registry.IsAwaitingListenerEnd(_account);
        }).ConfigureAwait(true);
        _time.Advance(ZaloRestartState.MaxDelay);

        Assert.False(await _registry.ResumeAsync(_organization, _account, default).ConfigureAwait(true));

        _deafListener.SetResult();
        await WaitForAsync(() => !_registry.IsAwaitingListenerEnd(_account)).ConfigureAwait(true);
    }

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

    private async Task<CancellationToken> StartAsync(bool backfill = false)
    {
        _runtime = new ZaloAccountRuntime(_services, _organization, _account, backfill);
        _runtime.Start();
        return await _listening.Task.WaitAsync(s_wait).ConfigureAwait(false);
    }

    private void Raise(ZaloConnectionStatus status)
        => _client.StatusChanged += NSubstitute.Raise.Event<EventHandler<ZaloSessionStatusChanged>>(_client, new ZaloSessionStatusChanged("uid-1", status, null));

    private static IEnumerable<TimeSpan> Minutes(params int[] minutes)
        => minutes.Select(static m => TimeSpan.FromMinutes(m));

    private void Lose(TimeSpan after)
    {
        this.Raise(ZaloConnectionStatus.Connected);
        _time.Advance(after);
        this.Raise(ZaloConnectionStatus.Disconnected);
    }

    private string[] LossLines()
        => [.. _log.Lines.Where(static line => line.Contains("lost its connection", StringComparison.Ordinal))];

    private int Fetches()
        => _client.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(IZaloClient.GetLastMessagesAsync));
}
