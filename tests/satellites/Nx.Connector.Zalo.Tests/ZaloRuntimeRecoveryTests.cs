// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloRuntimeRecoveryTests : IAsyncDisposable
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(15);

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IZaloClient _client = Substitute.For<IZaloClient>();
    private readonly IZaloLeaseManager _leases = Substitute.For<IZaloLeaseManager>();
    private readonly FakeTimeProvider _time = new();
    private readonly ZaloRuntimeRegistry _registry;

    // Every state the store accepted, in order; a write that throws is not recorded.
    private readonly ConcurrentQueue<(ChannelAccountState State, string Reason)> _states = new();

    // What the next listener runs do; afterwards a listener stays connected until it is stopped.
    private readonly ConcurrentQueue<Func<Task>> _listens = new();

    private int _listenCount;
    private int _stateFaults;
    private ChannelAccountState _failingState;

    public ZaloRuntimeRecoveryTests()
    {
        IZaloClientFactory factory = Substitute.For<IZaloClientFactory>();
        _ = factory.Create(Arg.Any<IWebProxy?>()).Returns(_client);
        ZaloRuntimeServices services = new(
            _accounts,
            _protector,
            factory,
            _api,
            new ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()),
            _time,
            NullLogger.Instance)
        {
            // These tests move the fake clock freely to pass retry delays; the call limit is not what they are about.
            CallTimeout = TimeSpan.FromDays(1),
        };

        _ = _accounts.GetSessionMaterialAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(this.Material());
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account));
        _ = _accounts.SetChannelAccountStateAsync(_organization, _account, Arg.Any<ChannelAccountState>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                ChannelAccountState state = call.ArgAt<ChannelAccountState>(2);
                if (state == _failingState && Interlocked.Decrement(ref _stateFaults) >= 0)
                {
                    return Task.FromException(DatabaseFault());
                }

                _states.Enqueue((state, call.ArgAt<string>(3)));
                return Task.CompletedTask;
            });
        _ = _leases.TryAcquireAsync("uid-1", Arg.Any<CancellationToken>()).Returns(true);
        this.LoginSucceeds();
        _ = _client.RunWithReconnectAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (_listens.TryDequeue(out Func<Task>? listen))
                {
                    _ = Interlocked.Increment(ref _listenCount);
                    return listen();
                }

                // Counted after the report: a test that waited for the count may then move the clock as far as it likes.
                this.RaiseStatus(ZaloConnectionStatus.Connected);
                _ = Interlocked.Increment(ref _listenCount);
                return Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>());
            });
        _ = _client.GetLastMessagesAsync(Arg.Any<ZaloSession>(), Arg.Any<string[]?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]));

        _registry = new ZaloRuntimeRegistry(services, _leases, 10);
    }

    public async ValueTask DisposeAsync()
    {
        await _registry.StopAllAsync(s_wait).ConfigureAwait(false);
        _registry.Dispose();
        _protector.Dispose();
        _client.Dispose();
    }

    [Theory]
    [InlineData("load")]
    [InlineData("persist")]
    [InlineData("listener")]
    public async Task DatabaseFault_LeavesDegraded_AndTheRestartIsActiveAgain(string step)
    {
        switch (step)
        {
            case "load":
                _ = _accounts.GetSessionMaterialAsync(_organization, _account, Arg.Any<CancellationToken>())
                    .Returns(_ => Task.FromException<byte[]?>(DatabaseFault()), _ => Task.FromResult<byte[]?>(this.Material()));
                break;
            case "persist":
                _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
                    .Returns(TestData.Session(TestData.Material(secret: "REFRESHED")));
                _ = _accounts.SaveSessionMaterialAsync(_organization, _account, Arg.Any<byte[]>(), "uid-1", "Zalo shop", Arg.Any<CancellationToken>())
                    .Returns(_ => Task.FromException(DatabaseFault()), _ => Task.CompletedTask);
                break;
            default:
                _listens.Enqueue(() => Task.FromException(DatabaseFault()));
                break;
        }

        await this.StartAndWaitForEndAsync().ConfigureAwait(true);
        Assert.Equal(ChannelAccountState.Degraded, _states.Last().State);

        await this.ResumeAfterAsync(ZaloRestartState.FirstDelay).ConfigureAwait(true);
        await WaitForAsync(() => _states.Last() == (ChannelAccountState.Active, string.Empty)).ConfigureAwait(true);

        Assert.DoesNotContain(_states, static s => s.State == ChannelAccountState.NeedsRelogin);
    }

    [Fact]
    public async Task FailedActiveWrite_IsRetried_WithoutAnotherLogin()
    {
        this.StateWriteFails(ChannelAccountState.Active, 2);

        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await WaitForAsync(() => Volatile.Read(ref _listenCount) == 1).ConfigureAwait(true);
        await this.AdvanceUntilAsync(() => _states.Contains((ChannelAccountState.Active, string.Empty))).ConfigureAwait(true);

        Assert.True(_registry.IsManaged(_account));
        Assert.DoesNotContain(_states, static s => s.State == ChannelAccountState.NeedsRelogin);
        _ = _api.ReceivedWithAnyArgs(1).LoginWithSessionAsync(default!, default, default);
    }

    [Fact]
    public async Task FailedStatusWrite_DoesNotEndStatusHandling()
    {
        this.StateWriteFails(ChannelAccountState.Degraded, 1);
        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await WaitForAsync(() => Volatile.Read(ref _listenCount) == 1).ConfigureAwait(true);

        this.RaiseStatus(ZaloConnectionStatus.Reconnecting);
        this.RaiseStatus(ZaloConnectionStatus.Connected);
        // The reader may fail the degraded write before the second status is raised, and then waits on the retry timer.
        await this.AdvanceUntilAsync(() => _states.Count(static s => s.State == ChannelAccountState.Active) == 2).ConfigureAwait(true);

        // The newer status superseded the failing write: it was not tried again.
        Assert.DoesNotContain(_states, static s => s.State == ChannelAccountState.Degraded);

        // The reconnect edge still ran although its degraded write failed.
        await WaitForAsync(() => _client.ReceivedCalls().Any(static c => c.GetMethodInfo().Name == nameof(IZaloClient.GetLastMessagesAsync))).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("network")]
    [InlineData("http status")]
    [InlineData("throttle")]
    [InlineData("no error_code")]
    [InlineData("timeout")]
    public async Task PassingLoginFault_IsNotTerminal(string fault)
    {
        this.LoginFails(fault switch
        {
            "network" => new HttpRequestException("unreachable"),
            "http status" => new ZaloApiException("HTTP 502 Bad Gateway", null),
            "throttle" => new ZaloApiException("slow down", 429),
            "no error_code" => new ZaloApiException("unreadable answer", -1),
            _ => new TimeoutException(),
        });

        await this.StartAndWaitForEndAsync().ConfigureAwait(true);

        Assert.Equal([(ChannelAccountState.Degraded, "connect_failed")], _states);
    }

    [Fact]
    public async Task ListenerThatEndsWithoutAStatus_IsRestarted_AndFetchesHistory()
    {
        _listens.Enqueue(() => Task.CompletedTask);
        await this.StartAndWaitForEndAsync().ConfigureAwait(true);
        Assert.Equal((ChannelAccountState.Degraded, "listener_stopped"), _states.Last());

        await this.ResumeAfterAsync(ZaloRestartState.FirstDelay).ConfigureAwait(true);

        await WaitForAsync(() => _client.ReceivedCalls().Any(static c => c.GetMethodInfo().Name == nameof(IZaloClient.GetLastMessagesAsync))).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("refused", "session_expired")]
    [InlineData("expired", "session_expired")]
    [InlineData("duplicate", "duplicate_connection")]
    [InlineData("unreadable", "session_unreadable")]
    public async Task TerminalCause_NeedsLogin_EvenWhenTheFirstWriteFails(string cause, string reason)
    {
        switch (cause)
        {
            case "refused":
                this.LoginFails(new ZaloApiException("refused", -101));
                break;
            case "expired":
                _listens.Enqueue(() => this.Report(ZaloConnectionStatus.SessionExpired));
                break;
            case "duplicate":
                _listens.Enqueue(() => this.Report(ZaloConnectionStatus.DuplicateConnection));
                break;
            default:
                _ = _accounts.GetSessionMaterialAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(new byte[64]);
                break;
        }

        this.StateWriteFails(ChannelAccountState.NeedsRelogin, 2);
        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));

        await this.AdvanceUntilAsync(() => !_registry.IsManaged(_account)).ConfigureAwait(true);

        Assert.Equal((ChannelAccountState.NeedsRelogin, reason), _states.Last());
    }

    [Fact]
    public async Task TerminalStatusNotYetStored_IsStoredByTheNextResume_WithoutLoggingIn()
    {
        _listens.Enqueue(() => this.Report(ZaloConnectionStatus.DuplicateConnection));
        this.StateWriteFails(ChannelAccountState.NeedsRelogin, 1);
        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await WaitForAsync(() => Volatile.Read(ref _stateFaults) == 0).ConfigureAwait(true);

        // The runtime object goes away (a lost lease) before its write succeeded.
        _leases.Lost += Raise.Event<Action>();
        await WaitForAsync(() => !_registry.IsManaged(_account)).ConfigureAwait(true);
        Assert.False(await _registry.ResumeAsync(_organization, _account, default).ConfigureAwait(true));

        Assert.Equal((ChannelAccountState.NeedsRelogin, "duplicate_connection"), _states.Last());
        _ = _api.ReceivedWithAnyArgs(1).LoginWithSessionAsync(default!, default, default);
    }

    [Fact]
    public async Task RepeatedFaults_WaitLongerEachTime_AndAStableRunResetsTheDelay()
    {
        this.LoginFails(new HttpRequestException("unreachable"));
        await this.StartAndWaitForEndAsync().ConfigureAwait(true);

        foreach (int seconds in new[] { 30, 60, 120 })
        {
            _time.Advance(TimeSpan.FromSeconds(seconds - 1));
            Assert.False(await _registry.ResumeAsync(_organization, _account, default).ConfigureAwait(true));
            _time.Advance(TimeSpan.FromSeconds(1));
            Assert.True(await _registry.ResumeAsync(_organization, _account, default).ConfigureAwait(true));
            await WaitForAsync(() => !_registry.IsManaged(_account)).ConfigureAwait(true);
        }

        // The fourth delay is 240 s; the run after it listens long enough to count as stable.
        TaskCompletionSource listener = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _listens.Enqueue(() => listener.Task);
        this.LoginSucceeds();
        await this.ResumeAfterAsync(TimeSpan.FromSeconds(240)).ConfigureAwait(true);
        await WaitForAsync(() => Volatile.Read(ref _listenCount) == 1).ConfigureAwait(true);
        _time.Advance(ZaloRestartState.StableRun);
        listener.SetException(DatabaseFault());
        await WaitForAsync(() => !_registry.IsManaged(_account)).ConfigureAwait(true);

        await this.ResumeAfterAsync(ZaloRestartState.FirstDelay).ConfigureAwait(true);
    }

    [Fact]
    public void Delay_NeverExceedsTheUpperBound()
    {
        ZaloRestartState restart = new();
        DateTimeOffset now = _time.GetUtcNow();

        for (int i = 0; i < 100; i++)
        {
            restart.RecordFault(now, TimeSpan.Zero);
        }

        Assert.Equal(now + ZaloRestartState.MaxDelay, restart.NotBefore);
    }

    [Fact]
    public async Task APersonsStart_DoesNotWaitForTheDelay()
    {
        this.LoginFails(new HttpRequestException("unreachable"));
        await this.StartAndWaitForEndAsync().ConfigureAwait(true);
        Assert.False(await _registry.ResumeAsync(_organization, _account, default).ConfigureAwait(true));

        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
    }

    [Fact]
    public async Task LostLease_WritesNoState_AndTheAccountRunsAgainOnceTheLeaseIsFree()
    {
        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        await WaitForAsync(() => _states.Contains((ChannelAccountState.Active, string.Empty))).ConfigureAwait(true);
        await WaitForAsync(() => Volatile.Read(ref _listenCount) == 1).ConfigureAwait(true);

        _leases.Lost += Raise.Event<Action>();
        await WaitForAsync(() => !_registry.IsManaged(_account)).ConfigureAwait(true);

        // The stored state is the next lease holder's to change; it stays one the supervisor restarts.
        Assert.Equal([(ChannelAccountState.Active, string.Empty)], _states);

        // Another replica holds the uid: nothing starts here.
        _ = _leases.TryAcquireAsync("uid-1", Arg.Any<CancellationToken>()).Returns(false);
        _time.Advance(ZaloRestartState.FirstDelay);
        Assert.False(await _registry.ResumeAsync(_organization, _account, default).ConfigureAwait(true));

        _ = _leases.TryAcquireAsync("uid-1", Arg.Any<CancellationToken>()).Returns(true);
        Assert.True(await _registry.ResumeAsync(_organization, _account, default).ConfigureAwait(true));
        await WaitForAsync(() => Volatile.Read(ref _listenCount) == 2).ConfigureAwait(true);
        Assert.DoesNotContain(_states, static s => s.State == ChannelAccountState.NeedsRelogin);
    }

    [Fact]
    public async Task LostLease_StopsEveryListenerAtOnce_WhileTheDatabaseHangs()
    {
        Guid second = Guid.CreateVersion7();
        _ = _accounts.GetSessionMaterialAsync(_organization, second, Arg.Any<CancellationToken>())
            .Returns(_protector.Protect(_organization, second, TestData.Material()));
        _ = _accounts.GetChannelAccountAsync(_organization, second, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, second, uid: "uid-2"));
        _ = _leases.TryAcquireAsync("uid-2", Arg.Any<CancellationToken>()).Returns(true);
        ConcurrentQueue<CancellationToken> listeners = new();
        _ = _client.RunWithReconnectAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                listeners.Enqueue(call.Arg<CancellationToken>());
                return Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>());
            });
        TaskCompletionSource hanging = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _accounts.SetChannelAccountStateAsync(_organization, Arg.Any<Guid>(), Arg.Any<ChannelAccountState>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(hanging.Task);
        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(true));
        Assert.True(await _registry.StartAsync(_organization, second, false, default).ConfigureAwait(true));
        await WaitForAsync(() => listeners.Count == 2).ConfigureAwait(true);

        _leases.Lost += Raise.Event<Action>();

        try
        {
            await WaitForAsync(() => listeners.All(static l => l.IsCancellationRequested)).ConfigureAwait(true);
        }
        finally
        {
            hanging.SetResult();
        }
    }

    private static InvalidOperationException DatabaseFault() => new("database unavailable");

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

    // For waits that end on a retry timer: the clock moves until the timer that exists by then has fired.
    private async Task AdvanceUntilAsync(Func<bool> condition)
        => await WaitForAsync(() =>
        {
            if (condition())
            {
                return true;
            }

            _time.Advance(TimeSpan.FromSeconds(1));
            return false;
        }).ConfigureAwait(false);

    private byte[] Material() => _protector.Protect(_organization, _account, TestData.Material());

    private void LoginSucceeds()
        => _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(TestData.Session(TestData.Material()));

    private void LoginFails(Exception exception)
        => _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(exception);

    private void StateWriteFails(ChannelAccountState state, int times)
    {
        _failingState = state;
        _stateFaults = times;
    }

    private void RaiseStatus(ZaloConnectionStatus status)
        => _client.StatusChanged += Raise.Event<EventHandler<ZaloSessionStatusChanged>>(_client, new ZaloSessionStatusChanged("uid-1", status, null));

    private Task Report(ZaloConnectionStatus status)
    {
        this.RaiseStatus(status);
        return Task.CompletedTask;
    }

    private async Task StartAndWaitForEndAsync()
    {
        Assert.True(await _registry.StartAsync(_organization, _account, false, default).ConfigureAwait(false));
        await WaitForAsync(() => !_registry.IsManaged(_account)).ConfigureAwait(false);
    }

    // Refused one second before the delay ends, accepted when it ends.
    private async Task ResumeAfterAsync(TimeSpan delay)
    {
        _time.Advance(delay - TimeSpan.FromSeconds(1));
        Assert.False(await _registry.ResumeAsync(_organization, _account, default).ConfigureAwait(false));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(await _registry.ResumeAsync(_organization, _account, default).ConfigureAwait(false));
    }
}
