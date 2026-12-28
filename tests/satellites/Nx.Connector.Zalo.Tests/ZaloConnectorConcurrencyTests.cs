// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.Runtime.Hosting;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloConnectorConcurrencyTests : IDisposable
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_spacing = TimeSpan.FromMilliseconds(1500);

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _accountA = Guid.CreateVersion7();
    private readonly Guid _accountB = Guid.CreateVersion7();
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IChannelRegistryStore _channelRegistry = Substitute.For<IChannelRegistryStore>();
    private readonly IConnectorCommandStore _commandStore = Substitute.For<IConnectorCommandStore>();
    private readonly IInboundEventStore _inboundEvents = Substitute.For<IInboundEventStore>();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly IMessageActionStore _actions = Substitute.For<IMessageActionStore>();
    private readonly IMessageStateStore _states = Substitute.For<IMessageStateStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
    private readonly IZaloClient _client = Substitute.For<IZaloClient>();
    private readonly IZaloLeaseManager _leases = Substitute.For<IZaloLeaseManager>();
    private readonly IPostgresNotificationListener _listener = Substitute.For<IPostgresNotificationListener>();
    private readonly TimerSignalingTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero), s_spacing);
    private readonly ZaloSession _sessionA = TestData.Session(TestData.Material("uid-1"));
    private readonly ZaloSession _sessionB = TestData.Session(TestData.Material("uid-2"));
    private ZaloRuntimeRegistry? _registry;
    private ZaloConnectorSupervisor? _supervisor;
    private Func<string, string, CancellationToken, Task>? _onNotification;
    private Func<CancellationToken, Task>? _onConnected;
    private CancellationTokenSource? _runCts;

    public ZaloConnectorConcurrencyTests()
    {
        _ = _sessions.GetSession(_accountA).Returns(_sessionA);
        _ = _sessions.GetSession(_accountB).Returns(_sessionB);
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        _ = _channelRegistry.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<OrganizationId>());
        _ = _accounts.GetChannelAccountAsync(_organization, _accountA, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _accountA, ChannelAccountState.Active, "uid-1"));
        _ = _accounts.GetChannelAccountAsync(_organization, _accountB, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _accountB, ChannelAccountState.Active, "uid-2"));
        _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>()).Returns(
        [
            TestData.Account(_organization, _accountA, ChannelAccountState.Active, "uid-1"),
            TestData.Account(_organization, _accountB, ChannelAccountState.Active, "uid-2"),
        ]);
        _ = _accounts.GetSessionMaterialAsync(_organization, _accountA, Arg.Any<CancellationToken>()).Returns(_protector.Protect(_organization, _accountA, TestData.Material("uid-1")));
        _ = _accounts.GetSessionMaterialAsync(_organization, _accountB, Arg.Any<CancellationToken>()).Returns(_protector.Protect(_organization, _accountB, TestData.Material("uid-2")));
        _ = _leases.TryAcquireAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(call => TestData.Session(call.Arg<ZaloSessionMaterial>()));
        _ = _client.RunWithReconnectAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _client.StatusChanged += Raise.Event<EventHandler<ZaloSessionStatusChanged>>(_client, new ZaloSessionStatusChanged("uid-1", ZaloConnectionStatus.Connected, null));
                return Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>());
            });
        _ = _listener
            .RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<Func<string, string, CancellationToken, Task>>(), Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _onNotification = call.Arg<Func<string, string, CancellationToken, Task>>();
                _onConnected = call.Arg<Func<CancellationToken, Task>>();
                return Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>());
            });
    }

    public void Dispose()
    {
        _runCts?.Dispose();
        _supervisor?.Dispose();
        _registry?.Dispose();
        _protector.Dispose();
        _client.Dispose();
    }

    [Fact]
    public async Task OutboundNotification_ManagedAccount_ReturnsBeforeSendFinishes()
    {
        this.Build(TimeSpan.Zero, [(_accountA, "uid-1")]);
        Gate gate = this.GateSends();
        Guid jobId = this.ClaimOnce(_accountA, 1)[0].Id;
        Task run = this.StartListener();
        await this.StartRuntimesAsync().ConfigureAwait(true);

        Task callback = _onNotification!(ZaloConnectorSupervisor.OutboundChannel, $"{_organization.Value}:{jobId}:{_accountA}", CancellationToken.None);
        await callback.WaitAsync(s_wait).ConfigureAwait(true);
        await gate.Began.Task.WaitAsync(s_wait).ConfigureAwait(true);
        Assert.False(gate.Release.Task.IsCompleted);
        _ = _jobs.DidNotReceiveWithAnyArgs().CompleteOutboundJobAsync(default, default, default!, default!, default);

        _ = gate.Release.TrySetResult();
        await _supervisor!.Dispatcher.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);
        await this.StopListenerAsync(run).ConfigureAwait(true);

        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, jobId, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CommandNotification_WhileAnAccountSendIsInFlight_IsProcessedImmediately()
    {
        this.Build(TimeSpan.Zero, [(_accountA, "uid-1")]);
        Gate gate = this.GateSends();
        _ = this.ClaimOnce(_accountA, 1);
        _ = _commandStore.ClaimConnectorCommandsAsync(_organization, ChannelKind.ZaloPersonal, Arg.Any<int>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).Returns(new ConnectorCommandClaim([], 0));
        Task run = this.StartListener();
        await this.StartRuntimesAsync().ConfigureAwait(true);
        await _onNotification!(ZaloConnectorSupervisor.OutboundChannel, $"{_organization.Value}:{Guid.NewGuid()}:{_accountA}", CancellationToken.None).WaitAsync(s_wait).ConfigureAwait(true);
        await gate.Began.Task.WaitAsync(s_wait).ConfigureAwait(true);

        await _onNotification(ZaloConnectorSupervisor.CommandChannel, $"{_organization.Value}:{Guid.NewGuid()}", CancellationToken.None).WaitAsync(s_wait).ConfigureAwait(true);

        Assert.False(gate.Release.Task.IsCompleted);
        _ = _commandStore.Received().ClaimConnectorCommandsAsync(_organization, ChannelKind.ZaloPersonal, Arg.Any<int>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
        _ = gate.Release.TrySetResult();
        await _supervisor!.Dispatcher.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);
        await this.StopListenerAsync(run).ConfigureAwait(true);
    }

    [Fact]
    public async Task Sweep_TwoManagedAccounts_ASlowSendDoesNotDelayB()
    {
        this.Build(TimeSpan.Zero, [(_accountA, "uid-1"), (_accountB, "uid-2")]);
        TaskCompletionSource releaseA = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource aBegan = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource bDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Guid jobA = this.ClaimOnce(_accountA, 1)[0].Id;
        OutboundJobRecord b = this.NewJob(_accountB);
        Guid jobB = b.Id;

        // B gets its job only once A's send is in flight, so B completing shows that A did not delay it.
        async Task<IReadOnlyList<OutboundJobRecord>> ClaimBAfterABeganAsync()
        {
            await aBegan.Task.ConfigureAwait(false);
            return Jobs(b);
        }

        _ = _jobs.ClaimOutboundJobsAsync(_organization, _accountB, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>())
            .Returns(_ => ClaimBAfterABeganAsync(), _ => Task.FromResult(Jobs()));
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => ReferenceEquals(call.Arg<ZaloSession>(), _sessionA) ? SlowAsync(aBegan, releaseA) : Task.FromResult(new ZaloSendResult("b", "b")));
        _ = _jobs.CompleteOutboundJobAsync(_organization, jobB, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = bDone.TrySetResult();
                return Task.CompletedTask;
            });

        await _supervisor!.SweepAsync(CancellationToken.None).WaitAsync(s_wait).ConfigureAwait(true);

        // A sweep returns before the logins finish: without this wait, the release below can precede A's send.
        await aBegan.Task.WaitAsync(s_wait).ConfigureAwait(true);
        await bDone.Task.WaitAsync(s_wait).ConfigureAwait(true);

        Assert.False(releaseA.Task.IsCompleted);
        _ = _jobs.DidNotReceive().CompleteOutboundJobAsync(_organization, jobA, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        _ = releaseA.TrySetResult();
        await _supervisor.Dispatcher.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, jobA, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SameAccount_SignalsWhileBusy_AreCoalesced_AndNeverRunConcurrently()
    {
        this.Build(TimeSpan.Zero, [(_accountA, "uid-1")]);
        Gate gate = this.GateSends();
        int active = 0;
        int maxActive = 0;
        int claims = 0;
        OutboundJobRecord job = this.NewJob(_accountA);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _accountA, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                int now = Interlocked.Increment(ref active);
                int seen;
                do
                {
                    seen = Volatile.Read(ref maxActive);
                }
                while (now > seen && Interlocked.CompareExchange(ref maxActive, now, seen) != seen);

                if (Interlocked.Increment(ref claims) == 1)
                {
                    return Jobs(job);
                }

                _ = Interlocked.Decrement(ref active);
                return Array.Empty<OutboundJobRecord>();
            });
        _ = _jobs.CompleteOutboundJobAsync(_organization, job.Id, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = Interlocked.Decrement(ref active);
                return Task.CompletedTask;
            });
        await this.StartRuntimesAsync().ConfigureAwait(true);

        _supervisor!.Dispatcher.Signal(_organization, _accountA, CancellationToken.None);
        await gate.Began.Task.WaitAsync(s_wait).ConfigureAwait(true);
        for (int i = 0; i < 4; i++)
        {
            _supervisor.Dispatcher.Signal(_organization, _accountA, CancellationToken.None);
        }

        _ = gate.Release.TrySetResult();
        await _supervisor.Dispatcher.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Equal(1, maxActive);
        Assert.Equal(2, claims);
    }

    [Fact]
    public async Task SameAccount_JobsStaySequential_AndSpacedByMinInterval()
    {
        this.Build(s_spacing, [(_accountA, "uid-1")]);
        OutboundJobRecord first = this.NewJob(_accountA);
        OutboundJobRecord second = this.NewJob(_accountA);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _accountA, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>())
            .Returns(Jobs(first, second), Jobs());
        ConcurrentQueue<DateTimeOffset> sendTimes = new();
        TaskCompletionSource secondSent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                sendTimes.Enqueue(_time.GetUtcNow());
                if (sendTimes.Count == 2)
                {
                    _ = secondSent.TrySetResult();
                }

                return Task.FromResult(new ZaloSendResult("m", "c"));
            });
        await this.StartRuntimesAsync().ConfigureAwait(true);
        DateTimeOffset start = _time.GetUtcNow();

        _supervisor!.Dispatcher.Signal(_organization, _accountA, CancellationToken.None);
        // The clock moves only once the second job's slot timer exists; a timer created later would be due too late.
        await _time.TimerCreated.WaitAsync(s_wait).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromMilliseconds(1400));
        _ = Assert.Single(sendTimes);
        _time.Advance(TimeSpan.FromMilliseconds(100));
        await secondSent.Task.WaitAsync(s_wait).ConfigureAwait(true);
        await _supervisor.Dispatcher.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

        DateTimeOffset[] times = [.. sendTimes];
        Assert.Equal(2, times.Length);
        Assert.True(times[1] - times[0] >= TimeSpan.FromMilliseconds(1500));
        Assert.Equal(start, times[0]);
        IEnumerable<string> order = _api.ReceivedCalls().Select(static c => c.GetMethodInfo().Name);
        Assert.Contains("SendTextAsync", order);
        _ = _jobs.Received(1).GetOutboundDispatchAsync(_organization, first.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Spacing_OfAccountA_DoesNotDelayAccountB()
    {
        this.Build(s_spacing, [(_accountA, "uid-1"), (_accountB, "uid-2")]);
        OutboundJobRecord a1 = this.NewJob(_accountA);
        OutboundJobRecord a2 = this.NewJob(_accountA);
        OutboundJobRecord b1 = this.NewJob(_accountB);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _accountA, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Jobs(a1, a2), Jobs());
        TaskCompletionSource bDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ZaloSendResult("m", "c"));
        _ = _jobs.CompleteOutboundJobAsync(_organization, b1.Id, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            _ = bDone.TrySetResult();
            return Task.CompletedTask;
        });
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _accountB, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Jobs(b1), Jobs());
        await this.StartRuntimesAsync().ConfigureAwait(true);

        _supervisor!.Dispatcher.Signal(_organization, _accountA, CancellationToken.None);
        // A is now waiting for its second slot.
        await _time.TimerCreated.WaitAsync(s_wait).ConfigureAwait(true);
        _supervisor.Dispatcher.Signal(_organization, _accountB, CancellationToken.None);
        await bDone.Task.WaitAsync(s_wait).ConfigureAwait(true);

        // The fake clock never moved: A's second job is still waiting for its slot.
        _ = _jobs.DidNotReceive().CompleteOutboundJobAsync(_organization, a2.Id, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        _time.Advance(s_spacing);
        await _supervisor.Dispatcher.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, a2.Id, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sweep_OneOrganizationFaults_RemainingOrganizationsAndAccountsStillProcessed()
    {
        this.Build(TimeSpan.Zero, []);
        OrganizationId organizationA = OrganizationId.NewVersion7();
        OrganizationId organizationB = OrganizationId.NewVersion7();
        Guid loggedOut = Guid.CreateVersion7();
        _ = _channelRegistry.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Organizations(organizationA, organizationB));
        _ = _channelRegistry.ListRegisteredChannelAccountsAsync(ChannelKind.ZaloPersonal, Arg.Any<CancellationToken>())
            .Returns(new List<(OrganizationId, Guid)> { (_organization, loggedOut) });
        _ = _accounts.GetChannelAccountAsync(_organization, loggedOut, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, loggedOut, ChannelAccountState.NeedsRelogin));
        _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>()).Returns([TestData.Account(_organization, loggedOut, ChannelAccountState.NeedsRelogin)]);
        _ = _commandStore.ClaimConnectorCommandsAsync(organizationA, ChannelKind.ZaloPersonal, Arg.Any<int>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("boom"));
        _ = _commandStore.ClaimConnectorCommandsAsync(organizationB, ChannelKind.ZaloPersonal, Arg.Any<int>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).Returns(new ConnectorCommandClaim([], 0));
        _ = _jobs.ClaimOutboundJobsAsync(_organization, loggedOut, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Array.Empty<OutboundJobRecord>());

        await _supervisor!.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        _ = _commandStore.Received().ClaimConnectorCommandsAsync(organizationB, ChannelKind.ZaloPersonal, Arg.Any<int>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).ClaimOutboundJobsAsync(_organization, loggedOut, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OutboundJob_ForAccountA_IsNeverSentWithAccountBsSession_WhenBothPumpsRunConcurrently()
    {
        this.Build(TimeSpan.Zero, [(_accountA, "uid-1"), (_accountB, "uid-2")]);
        OutboundJobRecord[] aJobs = [this.NewJob(_accountA), this.NewJob(_accountA), this.NewJob(_accountA)];
        OutboundJobRecord[] bJobs = [this.NewJob(_accountB), this.NewJob(_accountB), this.NewJob(_accountB)];
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _accountA, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Jobs(aJobs), Jobs());
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _accountB, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Jobs(bJobs), Jobs());
        ConcurrentBag<(string Thread, ZaloSession Session)> calls = [];
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                await Task.Yield();
                calls.Add((call.ArgAt<string>(1), call.Arg<ZaloSession>()));
                return new ZaloSendResult("m", "c");
            });
        await this.StartRuntimesAsync().ConfigureAwait(true);

        _supervisor!.Dispatcher.Signal(_organization, _accountA, CancellationToken.None);
        _supervisor.Dispatcher.Signal(_organization, _accountB, CancellationToken.None);
        await _supervisor.Dispatcher.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Equal(6, calls.Count);
        foreach ((string thread, ZaloSession session) in calls)
        {
            Assert.Same(thread == "thread-" + _accountA ? _sessionA : _sessionB, session);
        }
    }

    [Fact]
    public async Task Shutdown_CancelsPumps_ReleasesUnstartedJobs_AndRunAsyncReturns()
    {
        this.Build(TimeSpan.Zero, [(_accountA, "uid-1")]);
        OutboundJobRecord first = this.NewJob(_accountA);
        OutboundJobRecord second = this.NewJob(_accountA);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _accountA, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Jobs(first, second), Jobs());
        TaskCompletionSource began = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => HangAsync(began, call.Arg<CancellationToken>()));
        _runCts = new CancellationTokenSource();

        Task run = _supervisor!.RunAsync(_runCts.Token);
        await _onConnected!(_runCts.Token).WaitAsync(s_wait).ConfigureAwait(true);
        await began.Task.WaitAsync(s_wait).ConfigureAwait(true);
        await _runCts.CancelAsync().ConfigureAwait(true);
        _time.Advance(ShutdownTiming.DrainTime);

        await run.WaitAsync(s_wait).ConfigureAwait(true);
        _ = _jobs.Received(1).ReleaseUnstartedOutboundJobsAsync(_organization, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(second.Id)), Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobAsync(default, default, default!, default, default);
        _ = _jobs.DidNotReceiveWithAnyArgs().CompleteOutboundJobAsync(default, default, default!, default!, default);
    }

    [Fact]
    public void ListenerErrorObserver_LogsExceptionTypeOnly_NeverTheMessage()
    {
        RecordingLogger logger = new();

        ZaloConnectorSupervisor.CreateListenerErrorObserver(logger)(new InvalidOperationException("CANARY-text-+84-912-345-678"));

        RecordingLogger.Entry entry = Assert.Single(logger.Entries);
        Assert.Contains("InvalidOperationException", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("CANARY", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("912", entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
    }

    private static IReadOnlyList<OrganizationId> Organizations(params OrganizationId[] organizations) => organizations;

    private static IReadOnlyList<OutboundJobRecord> Jobs(params OutboundJobRecord[] jobs) => jobs;

    private static async Task<ZaloSendResult> SlowAsync(TaskCompletionSource began, TaskCompletionSource release)
    {
        _ = began.TrySetResult();
        await release.Task.ConfigureAwait(false);
        return new ZaloSendResult("a", "a");
    }

    private static async Task<ZaloSendResult> HangAsync(TaskCompletionSource began, CancellationToken ct)
    {
        _ = began.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
        return new ZaloSendResult("never", "never");
    }

    private void Build(TimeSpan minInterval, (Guid Account, string Uid)[] registered)
    {
        IZaloClientFactory factory = Substitute.For<IZaloClientFactory>();
        _ = factory.Create(Arg.Any<IWebProxy?>()).Returns(_client);
        ZaloRuntimeServices services = new(_accounts, _protector, factory, _api, new ZaloInboundMapper(_inboundEvents, NullLogger.Instance, TestData.Recalls()), _time, NullLogger.Instance);
        _registry = new ZaloRuntimeRegistry(services, _leases, 10);
        ZaloCommandProcessor commands = new(_accounts, _commandStore, _states, factory, _api, _protector, _registry, _time, NullLogger.Instance, new ZaloHistoryCommandHandler(_commandStore, _api, null, new ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()), new ZaloMarkerAccountThrottle(), false, TimeSpan.FromSeconds(30), _time, NullLogger.Instance));
        ZaloOutboundSender sender = new(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, minInterval, NullLogger.Instance);
        _supervisor = new ZaloConnectorSupervisor(_accounts, _channelRegistry, _listener, _registry, commands, sender, _leases, TimeSpan.FromMinutes(1), _time, NullLogger.Instance, null, null);
        _ = _channelRegistry.ListRegisteredChannelAccountsAsync(ChannelKind.ZaloPersonal, Arg.Any<CancellationToken>())
            .Returns(registered.Select(r => (_organization, r.Account)).ToList());
    }

    // Starts the runtimes through the sweep's restore step, then drains the signals that sweep raised.
    private async Task StartRuntimesAsync()
    {
        IReadOnlyList<(OrganizationId, Guid)> list = await _channelRegistry.ListRegisteredChannelAccountsAsync(ChannelKind.ZaloPersonal, CancellationToken.None).ConfigureAwait(true);
        foreach ((OrganizationId organization, Guid account) in list)
        {
            Assert.True(await _registry!.StartAsync(organization, account, false, CancellationToken.None).ConfigureAwait(true));
        }

        // A send is signalled only for an account that has a session and is stored as active.
        async Task SendableAsync()
        {
            while (!list.All(entry => _registry!.CanSend(entry.Item2)))
            {
                await Task.Yield();
            }
        }

        await SendableAsync().WaitAsync(s_wait).ConfigureAwait(true);
    }

    private Task StartListener()
    {
        _runCts = new CancellationTokenSource();
        return _supervisor!.RunAsync(_runCts.Token);
    }

    private async Task StopListenerAsync(Task run)
    {
        await _runCts!.CancelAsync().ConfigureAwait(false);
        await run.WaitAsync(s_wait).ConfigureAwait(false);
    }

    private Gate GateSends()
    {
        Gate gate = new();
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => SlowAsync(gate.Began, gate.Release));
        return gate;
    }

    private IReadOnlyList<OutboundJobRecord> ClaimOnce(Guid account, int count)
    {
        OutboundJobRecord[] jobs = [.. Enumerable.Range(0, count).Select(_ => this.NewJob(account))];
        _ = _jobs.ClaimOutboundJobsAsync(_organization, account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Jobs(jobs), Jobs());
        return jobs;
    }

    private OutboundJobRecord NewJob(Guid account)
    {
        OutboundJobRecord job = new()
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = account,
            ConversationId = Guid.CreateVersion7(),
            MessageId = Guid.CreateVersion7(),
            State = OutboundJobState.Sending,
            Attempts = 1,
        };
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(job.Id, account, job.ConversationId, job.MessageId, "thread-" + account, "xin chào", null));
        return job;
    }

    // Completes once a timer with the watched due time exists, so a test never steps the clock past a wait that has not begun.
    private sealed class TimerSignalingTimeProvider(DateTimeOffset start, TimeSpan watched) : FakeTimeProvider(start)
    {
        private readonly TaskCompletionSource _created = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task TimerCreated => _created.Task;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            if (dueTime == watched)
            {
                _ = _created.TrySetResult();
            }

            return timer;
        }
    }

    private sealed class Gate
    {
        public TaskCompletionSource Began { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<Entry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Entries.Add(new Entry(formatter(state, exception), exception));

        public sealed record Entry(string Message, Exception? Exception);
    }
}
