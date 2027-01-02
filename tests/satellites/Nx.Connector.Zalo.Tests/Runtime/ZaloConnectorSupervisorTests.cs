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
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Infrastructure.Persistence;
using Xunit;
using Zalo.Net.Contracts;
using Nx.Connector.Zalo.Api;
using Nx.Connector.Zalo.Markers;
using Nx.Satellites.Runtime.Commands;

namespace Nx.Connector.Zalo.Tests.Runtime;

public sealed class ZaloConnectorSupervisorTests : IDisposable, IAsyncLifetime
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(15);

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IChannelRegistryStore _channelRegistry = Substitute.For<IChannelRegistryStore>();
    private readonly IOrganizationDirectory _organizations = Substitute.For<IOrganizationDirectory>();
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    private readonly IInboundEventStore _inboundEvents = Substitute.For<IInboundEventStore>();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly IReactionJobStore _actions = Substitute.For<IReactionJobStore>();
    private readonly IChannelMessageStateStore _states = Substitute.For<IChannelMessageStateStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IZaloClient _client = Substitute.For<IZaloClient>();
    private readonly IZaloUidLeases _leases = Substitute.For<IZaloUidLeases>();
    private readonly FakeTimeProvider _time = new();
    private readonly ZaloRuntimeRegistry _registry;
    private CancellationTokenSource? _runCts;
    private Task? _run;
    private readonly ZaloConnectorSupervisor _supervisor;
    private readonly TaskCompletionSource _listening = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ZaloConnectorSupervisorTests()
    {
        IZaloClientFactory factory = Substitute.For<IZaloClientFactory>();
        _ = factory.Create(Arg.Any<IWebProxy?>()).Returns(_client);
        ZaloRuntimeServices services = new(
            _accounts,
            _protector,
            factory,
            _api,
            new ZaloInboundMapper(_inboundEvents, NullLogger.Instance, TestData.Recalls()),
            _time,
            NullLogger.Instance);
        _registry = new ZaloRuntimeRegistry(services, _leases, 10);
        ConnectorCommandPump commands = TestCommands.Pump(_accounts, _commands, _states, factory, _api, _protector, _registry, _time, NullLogger.Instance, new ZaloHistoryCommandHandler(_commands, _api, null, new ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()), new ZaloAccountThrottle(), false, TimeSpan.FromSeconds(30), _time, NullLogger.Instance));
        ZaloOutboundDelivery sender = new(_jobs, _actions, _states, _accounts, _media, _registry, _api, _time, TimeSpan.Zero, NullLogger.Instance);
        _supervisor = new ZaloConnectorSupervisor(
            _accounts,
            _channelRegistry,
            _organizations,
            Substitute.For<IPostgresNotificationListener>(),
            _registry,
            commands,
            sender,
            _leases,
            TimeSpan.FromMinutes(1),
            _time,
            NullLogger.Instance,
            null,
            null);

        _ = _organizations.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<OrganizationId>());
        _ = _channelRegistry.ListRegisteredChannelAccountsAsync(ChannelKind.ZaloPersonal, Arg.Any<CancellationToken>())
            .Returns(new List<(OrganizationId, Guid)> { (_organization, _account) });
        _ = _accounts.GetSessionMaterialAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(_protector.Protect(_organization, _account, TestData.Material()));
        _ = _leases.TryAcquireAsync("uid-1", Arg.Any<CancellationToken>()).Returns(true);
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(TestData.Session(TestData.Material()));
        _ = _client.RunWithReconnectAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _client.StatusChanged += Raise.Event<EventHandler<ZaloSessionStatusChanged>>(_client, new ZaloSessionStatusChanged("uid-1", ZaloConnectionStatus.Connected, null));
                _ = _listening.TrySetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>());
            });
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_runCts is not null)
        {
            await _runCts.CancelAsync().ConfigureAwait(false);
            if (_run is not null)
            {
                try
                {
                    await _run.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Expected: the run was cancelled.
                }
            }

            _runCts.Dispose();
        }

        await _registry.StopAllAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _supervisor.Dispose();
        _registry.Dispose();
        _protector.Dispose();
        _client.Dispose();
    }

    [Theory]
    [InlineData(ChannelAccountState.NeedsRelogin)]
    [InlineData(ChannelAccountState.Disabled)]
    public async Task Sweep_UnmanagedAccountLoggedOut_FailsItsPendingJobs_AndStartsNothing(ChannelAccountState state)
    {
        _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>())
            .Returns([TestData.Account(_organization, _account, state)]);
        OutboundJobRecord job = NewJob(_organization, _account);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job]);

        await _supervisor.SweepAsync(default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobsAsync(
            _organization,
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(job.Id)),
            "account_not_active",
            Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).ClaimOutboundJobsAsync(
            _organization,
            _account,
            Arg.Is<OutboundTakeBack>(static t => t.ClaimLease == OutboundDeliveryPolicy.ClaimLease && t.SendLease == OutboundDeliveryPolicy.SendLease && t.InactiveReason == "account_not_active"),
            Arg.Is<int>(static n => n > 0),
            Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceive().ClaimOutboundJobsAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Is<OutboundTakeBack>(static t => t.InactiveReason == null), Arg.Any<int>(), Arg.Any<CancellationToken>());
        _ = _leases.DidNotReceiveWithAnyArgs().TryAcquireAsync(default!, default);
        Assert.False(_registry.IsManaged(_account));
    }

    [Fact]
    public void Constructor_OnlyOneOfFlusherAndPuller_Throws()
    {
        ZaloAccountThrottle throttle = new();
        ZaloConversationMarkerFlusher flusher = new(
            Substitute.For<IConversationMarkerPushStore>(), _accounts, _registry, Substitute.For<IZaloMarkerApi>(), throttle, _time, TimeSpan.FromSeconds(5), NullLogger.Instance);
        ZaloConversationMarkerPuller puller = new(
            Substitute.For<IConversationMarkerPullStore>(), _accounts, _registry, Substitute.For<IZaloMarkerApi>(), throttle, _time, TimeSpan.FromSeconds(5), NullLogger.Instance);
        ConnectorCommandPump commands = TestCommands.Pump(_accounts, _commands, _states, Substitute.For<IZaloClientFactory>(), _api, _protector, _registry, _time, NullLogger.Instance, new ZaloHistoryCommandHandler(_commands, _api, null, new ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()), new ZaloAccountThrottle(), false, TimeSpan.FromSeconds(30), _time, NullLogger.Instance));
        ZaloOutboundDelivery sender = new(_jobs, _actions, _states, _accounts, _media, _registry, _api, _time, TimeSpan.Zero, NullLogger.Instance);

        _ = Assert.Throws<ArgumentException>(() => new ZaloConnectorSupervisor(
            _accounts, _channelRegistry, _organizations, Substitute.For<IPostgresNotificationListener>(), _registry, commands, sender, _leases, TimeSpan.FromMinutes(1), _time, NullLogger.Instance, flusher, null));
        _ = Assert.Throws<ArgumentException>(() => new ZaloConnectorSupervisor(
            _accounts, _channelRegistry, _organizations, Substitute.For<IPostgresNotificationListener>(), _registry, commands, sender, _leases, TimeSpan.FromMinutes(1), _time, NullLogger.Instance, null, puller));
        using ZaloConnectorSupervisor both = new(
            _accounts, _channelRegistry, _organizations, Substitute.For<IPostgresNotificationListener>(), _registry, commands, sender, _leases, TimeSpan.FromMinutes(1), _time, NullLogger.Instance, flusher, puller);
        Assert.NotNull(both.MarkerPump);
    }

    [Fact]
    public async Task Sweep_UnmanagedActiveAccount_IsStarted_AndItsJobsAreNotFailedByTheDrain()
    {
        _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>())
            .Returns([TestData.Account(_organization, _account)]);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account));
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Array.Empty<OutboundJobRecord>());

        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await this.WaitUntilSendableAsync().ConfigureAwait(true);
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await this.WaitUntilSettledAsync().ConfigureAwait(true);

        Assert.True(_registry.IsManaged(_account));
        _ = _jobs.Received().ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobAsync(default, default, default!, default, default);
        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobsAsync(default, default!, default!, default);
    }

    [Fact]
    public async Task Sweep_AfterAFault_StartsTheAccountOnlyWhenItsDelayHasPassed()
    {
        _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>())
            .Returns([TestData.Account(_organization, _account, ChannelAccountState.Degraded)]);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account, ChannelAccountState.Degraded));
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns<ZaloSession>(_ => throw new System.Net.Http.HttpRequestException("unreachable"));
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await this.WaitUntilUnmanagedAsync().ConfigureAwait(true);

        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        Assert.False(_registry.IsManaged(_account));
        _time.Advance(ZaloRestartState.FirstDelay);
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await this.WaitUntilUnmanagedAsync().ConfigureAwait(true);

        _ = _api.ReceivedWithAnyArgs(2).LoginWithSessionAsync(default!, default, default);
    }

    [Fact]
    public async Task Sweep_ListenerThatNeverConnects_IsCancelled_AndStartedAgainAfterTheDelay()
    {
        _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>())
            .Returns([TestData.Account(_organization, _account, ChannelAccountState.Degraded)]);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account, ChannelAccountState.Degraded));
        List<CancellationToken> listeners = [];
        _ = _client.RunWithReconnectAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                lock (listeners)
                {
                    listeners.Add(call.Arg<CancellationToken>());
                }

                _ = _listening.TrySetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>());
            });
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _listening.Task.WaitAsync(s_wait).ConfigureAwait(true);

        _time.Advance(TimeSpan.FromMinutes(7));
        await this.WaitUntilUnmanagedAsync().ConfigureAwait(true);

        Assert.True(listeners[0].IsCancellationRequested);
        _ = _accounts.Received(1).SetChannelAccountStateAsync(_organization, _account, ChannelAccountState.Degraded, "listener_failed", Arg.Any<CancellationToken>());
        _ = _accounts.DidNotReceive().SetChannelAccountStateAsync(_organization, _account, ChannelAccountState.Active, Arg.Any<string>(), Arg.Any<CancellationToken>());

        _time.Advance(ZaloRestartState.FirstDelay);
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        int Count()
        {
            lock (listeners)
            {
                return listeners.Count;
            }
        }

        await TestData.WaitForAsync(() => Count() >= 2).ConfigureAwait(true);

    }

    [Fact]
    public async Task Sweep_AccountStillLoggingIn_LeavesItsJobsPending()
    {
        _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>())
            .Returns([TestData.Account(_organization, _account, ChannelAccountState.Degraded)]);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account, ChannelAccountState.Degraded));
        TaskCompletionSource<ZaloSession> login = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(call => login.Task.WaitAsync(call.Arg<CancellationToken>()));
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>())
            .Returns([NewJob(_organization, _account)]);

        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _supervisor.OutboundPump.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

        Assert.True(_registry.IsManaged(_account));
        _ = _jobs.DidNotReceive().ClaimOutboundJobsAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobAsync(default, default, default!, default, default);

        // Once it can send, the jobs are claimed without waiting for another sweep.
        TaskCompletionSource claimed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = claimed.TrySetResult();
                return Task.FromResult<IReadOnlyList<OutboundJobRecord>>([]);
            });
        login.SetResult(TestData.Session(TestData.Material()));
        await claimed.Task.WaitAsync(s_wait).ConfigureAwait(true);
    }

    [Fact]
    public async Task Sweep_ManagedAccounts_ReadNoAccountsAtAll()
    {
        _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>())
            .Returns([TestData.Account(_organization, _account)]);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account));
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Array.Empty<OutboundJobRecord>());
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        Assert.True(_registry.IsManaged(_account));
        await this.WaitUntilSendableAsync().ConfigureAwait(true);
        await this.WaitUntilSettledAsync().ConfigureAwait(true);
        _accounts.ClearReceivedCalls();

        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _supervisor.OutboundPump.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

        _ = _accounts.DidNotReceiveWithAnyArgs().ListChannelAccountsAsync(default, default);
        _ = _accounts.DidNotReceiveWithAnyArgs().GetChannelAccountAsync(default, default, default);
    }

    [Fact]
    public async Task Sweep_ManyUnmanagedAccountsOfOneOrganization_ListsOrganizationOnce()
    {
        Guid[] ids = [Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7()];
        _ = _channelRegistry.ListRegisteredChannelAccountsAsync(ChannelKind.ZaloPersonal, Arg.Any<CancellationToken>())
            .Returns(ids.Select(id => (_organization, id)).ToList());
        _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>())
            .Returns([.. ids.Select(id => TestData.Account(_organization, id, ChannelAccountState.NeedsRelogin))]);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, Arg.Any<Guid>(), Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Array.Empty<OutboundJobRecord>());

        await _supervisor.SweepAsync(default).ConfigureAwait(true);

        _ = _accounts.Received(1).ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>());
        _ = _accounts.DidNotReceiveWithAnyArgs().GetChannelAccountAsync(default, default, default);
        foreach (Guid id in ids)
        {
            _ = _jobs.Received(1).ClaimOutboundJobsAsync(_organization, id, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task MarkerSwitchOff_NoMarkerChannelListened_NoFlushCalls()
    {
        IConversationMarkerPushStore pushes = Substitute.For<IConversationMarkerPushStore>();
        (ZaloConnectorSupervisor supervisor, IReadOnlyList<string>? channels, Func<string, string, CancellationToken, Task>? onNotification) = await this.RunMarkerSupervisorAsync(null, null).ConfigureAwait(true);
        using (supervisor)
        {
            Assert.Null(supervisor.MarkerPump);
            Assert.DoesNotContain(NotificationChannels.Marker, channels!);
            await onNotification!(NotificationChannels.Marker, $"{_organization.Value}:{Guid.NewGuid()}:{_account}", CancellationToken.None).WaitAsync(s_wait).ConfigureAwait(true);
        }

        _ = pushes.DidNotReceiveWithAnyArgs().ClaimDueMarkerPushesAsync(default, default, default, default);
    }

    [Fact]
    public async Task MarkerSwitchOn_NotificationSignalsFlushForManagedAccountOnly()
    {
        IConversationMarkerPushStore pushes = Substitute.For<IConversationMarkerPushStore>();
        _ = pushes.ClaimDueMarkerPushesAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<ConversationMarkerPush>());
        ZaloAccountThrottle throttle = new();
        ZaloConversationMarkerFlusher flusher = new(pushes, _accounts, _registry, Substitute.For<IZaloMarkerApi>(), throttle, _time, TimeSpan.FromSeconds(5), NullLogger.Instance);
        IConversationMarkerPullStore pulls = Substitute.For<IConversationMarkerPullStore>();
        _ = pulls.ReadMarkerStatesAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns<Task<ConversationMarkerLocalSnapshot>>(_ => throw new InvalidOperationException("pull store is not under test here"));
        ZaloConversationMarkerPuller puller = new(pulls, _accounts, _registry, Substitute.For<IZaloMarkerApi>(), throttle, _time, TimeSpan.FromSeconds(5), NullLogger.Instance);
        (ZaloConnectorSupervisor supervisor, IReadOnlyList<string>? channels, Func<string, string, CancellationToken, Task>? onNotification) = await this.RunMarkerSupervisorAsync(flusher, puller).ConfigureAwait(true);
        using (supervisor)
        {
            Assert.Contains(NotificationChannels.Marker, channels!);
            Assert.NotNull(supervisor.MarkerPump);

            // Make the account managed through the regular sweep, then signal a managed and an unmanaged account.
            _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>()).Returns([TestData.Account(_organization, _account)]);
            _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
            _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Array.Empty<OutboundJobRecord>());
            await _supervisor.SweepAsync(default).ConfigureAwait(true);
            await this.WaitUntilSettledAsync().ConfigureAwait(true);
            pushes.ClearReceivedCalls();
            Guid stranger = Guid.CreateVersion7();

            await onNotification!(NotificationChannels.Marker, $"{_organization.Value}:{Guid.NewGuid()}:{stranger}", CancellationToken.None).WaitAsync(s_wait).ConfigureAwait(true);
            await onNotification(NotificationChannels.Marker, $"{_organization.Value}:{Guid.NewGuid()}:{_account}", CancellationToken.None).WaitAsync(s_wait).ConfigureAwait(true);
            await supervisor.MarkerPump!.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);
        }

        _ = pushes.Received(1).ClaimDueMarkerPushesAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>());
        _ = pushes.DidNotReceive().ClaimDueMarkerPushesAsync(_organization, Arg.Is<Guid>(id => id != _account), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Run_NeverRunsTwoSweepsAtOnce()
    {
        Func<CancellationToken, Task>? catchUp = null;
        IPostgresNotificationListener listener = Substitute.For<IPostgresNotificationListener>();
        TaskCompletionSource captured = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = listener
            .RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<Func<string, string, CancellationToken, Task>>(), Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                catchUp = call.Arg<Func<CancellationToken, Task>>();
                _ = captured.TrySetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>());
            });
        TaskCompletionSource ping = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _leases.PingAsync(Arg.Any<CancellationToken>()).Returns(ping.Task);
        _ = _channelRegistry.ListRegisteredChannelAccountsAsync(ChannelKind.ZaloPersonal, Arg.Any<CancellationToken>())
            .Returns(new List<(OrganizationId, Guid)>());
        ConnectorCommandPump commands = TestCommands.Pump(_accounts, _commands, _states, Substitute.For<IZaloClientFactory>(), _api, _protector, _registry, _time, NullLogger.Instance, new ZaloHistoryCommandHandler(_commands, _api, null, new ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()), new ZaloAccountThrottle(), false, TimeSpan.FromSeconds(30), _time, NullLogger.Instance));
        ZaloOutboundDelivery sender = new(_jobs, _actions, _states, _accounts, _media, _registry, _api, _time, TimeSpan.Zero, NullLogger.Instance);
        using ZaloConnectorSupervisor supervisor = new(_accounts, _channelRegistry, _organizations, listener, _registry, commands, sender, _leases, TimeSpan.FromMinutes(1), _time, NullLogger.Instance, null, null);
        _runCts = new CancellationTokenSource();
        _run = supervisor.RunAsync(_runCts.Token);
        await captured.Task.WaitAsync(s_wait).ConfigureAwait(true);

        Task first = catchUp!(_runCts.Token);
        Task second = catchUp(_runCts.Token);

        _ = _leases.Received(1).PingAsync(Arg.Any<CancellationToken>());

        ping.SetResult();
        await Task.WhenAll(first, second).WaitAsync(s_wait).ConfigureAwait(true);
        _ = _leases.Received(2).PingAsync(Arg.Any<CancellationToken>());
    }

    // Starts a second supervisor over the shared registry with a capturing listener; the run is left going until the test ends.
    private async Task<(ZaloConnectorSupervisor Supervisor, IReadOnlyList<string>? Channels, Func<string, string, CancellationToken, Task>? OnNotification)> RunMarkerSupervisorAsync(ZaloConversationMarkerFlusher? flusher, ZaloConversationMarkerPuller? puller)
    {
        IPostgresNotificationListener listener = Substitute.For<IPostgresNotificationListener>();
        IReadOnlyList<string>? channels = null;
        Func<string, string, CancellationToken, Task>? onNotification = null;
        TaskCompletionSource captured = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = listener
            .RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<Func<string, string, CancellationToken, Task>>(), Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                channels = call.Arg<IReadOnlyList<string>>();
                onNotification = call.Arg<Func<string, string, CancellationToken, Task>>();
                _ = captured.TrySetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>());
            });
        IZaloClientFactory factory = Substitute.For<IZaloClientFactory>();
        ConnectorCommandPump commands = TestCommands.Pump(_accounts, _commands, _states, factory, _api, _protector, _registry, _time, NullLogger.Instance, new ZaloHistoryCommandHandler(_commands, _api, null, new ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()), new ZaloAccountThrottle(), false, TimeSpan.FromSeconds(30), _time, NullLogger.Instance));
        ZaloOutboundDelivery sender = new(_jobs, _actions, _states, _accounts, _media, _registry, _api, _time, TimeSpan.Zero, NullLogger.Instance);
        ZaloConnectorSupervisor supervisor = new(_accounts, _channelRegistry, _organizations, listener, _registry, commands, sender, _leases, TimeSpan.FromMinutes(1), _time, NullLogger.Instance, flusher, puller);
        _runCts = new CancellationTokenSource();
        _run = supervisor.RunAsync(_runCts.Token);
        await captured.Task.WaitAsync(s_wait).ConfigureAwait(true);
        return (supervisor, channels, onNotification);
    }

    // The first await proves the background runtime finished its account-store reads (it reached the listener);
    // the second proves the signalled pump pass has finished.
    private async Task WaitUntilSettledAsync()
    {
        await _listening.Task.WaitAsync(s_wait).ConfigureAwait(true);
        await _supervisor.OutboundPump.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);
    }

    // Outbound jobs are claimed only once the runtime has a session and has stored the account as active.
    [Fact]
    public async Task Sweep_StampsOnlyTheAccountsItRuns_NotOneOverTheLimitNorOneLeasedElsewhere()
    {
        // The registry holds ten runtimes: of twelve accounts one is leased by another process and one is over the limit.
        Guid[] ids = [.. Enumerable.Range(0, 12).Select(static _ => Guid.CreateVersion7())];
        ChannelAccountRecord[] records = [.. ids.Select((id, i) => TestData.Account(_organization, id, ChannelAccountState.Degraded, "uid-" + i))];
        _ = _channelRegistry.ListRegisteredChannelAccountsAsync(ChannelKind.ZaloPersonal, Arg.Any<CancellationToken>())
            .Returns(ids.Select(id => (_organization, id)).ToList());
        _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>()).Returns(records);
        foreach (ChannelAccountRecord record in records)
        {
            _ = _accounts.GetChannelAccountAsync(_organization, record.Id, Arg.Any<CancellationToken>()).Returns(record);
            _ = _leases.TryAcquireAsync(record.ExternalAccountUid!, Arg.Any<CancellationToken>()).Returns(record.Id != ids[0]);
        }

        // A sign-in that never ends keeps every started runtime owned by this process.
        _ = _accounts.GetSessionMaterialAsync(_organization, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>()).ContinueWith<byte[]?>(static _ => null, TaskScheduler.Default));
        List<(OrganizationId Organization, Guid[] Ids)> stamps = [];
        _ = _accounts.MarkChannelAccountsServedAsync(Arg.Any<OrganizationId>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                stamps.Add((call.Arg<OrganizationId>(), [.. call.Arg<IReadOnlyList<Guid>>()]));
                return Task.CompletedTask;
            });

        // The first sweep after a process start restores the runtimes and stamps them; the next one finds them running.
        for (int sweep = 0; sweep < 2; sweep++)
        {
            await _supervisor.SweepAsync(default).ConfigureAwait(true);

            (OrganizationId organization, Guid[] stamped) = Assert.Single(stamps);
            Assert.Equal(_organization, organization);
            Assert.Equal(ids[1..11].Order(), stamped.Order());
            stamps.Clear();
        }
    }

    [Fact]
    public async Task Sweep_FailingStamp_DoesNotStopTheSweep()
    {
        _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>())
            .Returns([TestData.Account(_organization, _account)]);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account));
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Array.Empty<OutboundJobRecord>());
        _ = _accounts.MarkChannelAccountsServedAsync(_organization, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("boom")));
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await this.WaitUntilSendableAsync().ConfigureAwait(true);
        await this.WaitUntilSettledAsync().ConfigureAwait(true);

        // The first sweep's stamp of the restored account failed, and the sweep still went on.
        _ = _accounts.Received(1).MarkChannelAccountsServedAsync(_organization, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
        _ = _organizations.Received(1).ListOrganizationIdsAsync(Arg.Any<CancellationToken>());
        _accounts.ClearReceivedCalls();
        _channelRegistry.ClearReceivedCalls();
        _organizations.ClearReceivedCalls();
        _jobs.ClearReceivedCalls();

        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _supervisor.OutboundPump.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

        _ = _accounts.Received(1).MarkChannelAccountsServedAsync(_organization, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
        _ = _organizations.Received(1).ListOrganizationIdsAsync(Arg.Any<CancellationToken>());
        _ = _jobs.Received().ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>());
    }

    private Task WaitUntilSendableAsync() => TestData.WaitForAsync(() => _registry.CanSend(_account));

    private Task WaitUntilUnmanagedAsync() => TestData.WaitForAsync(() => !_registry.IsManaged(_account));

    private static OutboundJobRecord NewJob(OrganizationId organization, Guid account)
        => new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = account,
            ConversationId = Guid.CreateVersion7(),
            MessageId = Guid.CreateVersion7(),
            State = OutboundJobState.Sending,
            Attempts = 1,
        };
}
