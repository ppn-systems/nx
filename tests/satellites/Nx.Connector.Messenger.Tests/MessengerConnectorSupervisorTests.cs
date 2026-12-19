// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Inbound;
using Nx.Connector.Messenger.Outbound;
using Nx.Connector.Messenger.Runtime;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Xunit;

namespace Nx.Connector.Messenger.Tests;

public sealed class MessengerConnectorSupervisorTests
{
    private static readonly IReadOnlyList<OutboundJobRecord> s_none = [];

    private readonly List<(OrganizationId, Guid)> _registered = [];
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly IChannelRegistryStore _registry = Substitute.For<IChannelRegistryStore>();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly MessengerOutboundDispatcher _dispatcher;
    private readonly IMessengerMediaSignal _mediaSignal = Substitute.For<IMessengerMediaSignal>();
    private readonly MessengerConnectorSupervisor _supervisor;

    public MessengerConnectorSupervisorTests()
    {
        FakeTimeProvider time = new();
        MessengerOutboundSender sender = new(_jobs, _accounts, Substitute.For<IMessengerGraphClient>(), TestData.Options(), time, NullLogger.Instance);
        _dispatcher = new MessengerOutboundDispatcher(sender, NullLogger.Instance);
        _supervisor = new MessengerConnectorSupervisor(
            _registry,
            _accounts,
            Substitute.For<IPostgresNotificationListener>(),
            sender,
            _dispatcher,
            _mediaSignal,
            TimeSpan.FromSeconds(30),
            time,
            NullLogger.Instance);
        _ = _jobs.ClaimOutboundJobsAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(s_none);
    }

    [Fact]
    public async Task Sweep_SignalsOnlyActiveFacebookAccounts()
    {
        Guid active = this.Register(ChannelAccountState.Active);
        Guid relogin = this.Register(ChannelAccountState.NeedsRelogin);
        Guid degraded = this.Register(ChannelAccountState.Degraded);

        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _dispatcher.WhenIdleAsync().ConfigureAwait(true);

        _ = _registry.Received(1).ListRegisteredChannelAccountsAsync(ChannelKind.FacebookPage, Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).ReclaimStaleOutboundJobsAsync(_organization, active, Arg.Any<TimeSpan>(), Arg.Any<TimeSpan>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceive().ReclaimStaleOutboundJobsAsync(_organization, relogin, Arg.Any<TimeSpan>(), Arg.Any<TimeSpan>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceive().ReclaimStaleOutboundJobsAsync(_organization, degraded, Arg.Any<TimeSpan>(), Arg.Any<TimeSpan>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sweep_SignalsMediaProcessorForNonDisabledAccounts()
    {
        Guid active = this.Register(ChannelAccountState.Active);
        Guid relogin = this.Register(ChannelAccountState.NeedsRelogin);
        Guid degraded = this.Register(ChannelAccountState.Degraded);
        Guid disabled = this.Register(ChannelAccountState.Disabled);

        await _supervisor.SweepAsync(default).ConfigureAwait(true);

        _mediaSignal.Received(1).Signal(_organization, active, Arg.Any<CancellationToken>());
        _mediaSignal.Received(1).Signal(_organization, relogin, Arg.Any<CancellationToken>());
        _mediaSignal.Received(1).Signal(_organization, degraded, Arg.Any<CancellationToken>());
        _mediaSignal.DidNotReceive().Signal(_organization, disabled, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task InboundNotification_SignalsMediaProcessorForManagedAccountsOfThatOrganizationOnly()
    {
        Guid mine = this.Register(ChannelAccountState.Active);
        OrganizationId otherOrganization = OrganizationId.NewVersion7();
        Guid theirs = Guid.CreateVersion7();
        _registered.Add((otherOrganization, theirs));
        _ = _accounts.GetChannelAccountAsync(otherOrganization, theirs, Arg.Any<CancellationToken>()).Returns(TestData.Account(otherOrganization, theirs));
        _ = _registry.ListRegisteredChannelAccountsAsync(ChannelKind.FacebookPage, Arg.Any<CancellationToken>()).Returns([.. _registered]);
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        _mediaSignal.ClearReceivedCalls();

        await _supervisor.OnNotificationAsync("nx_omni_inbound", $"{_organization.Value}:{Guid.CreateVersion7()}", default).ConfigureAwait(true);

        _mediaSignal.Received(1).Signal(_organization, mine, Arg.Any<CancellationToken>());
        _mediaSignal.DidNotReceive().Signal(otherOrganization, theirs, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("not-a-guid:also-not")]
    public async Task InboundNotification_MalformedPayload_IsIgnored(string payload)
    {
        _ = this.Register(ChannelAccountState.Active);
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        _mediaSignal.ClearReceivedCalls();

        await _supervisor.OnNotificationAsync("nx_omni_inbound", payload, default).ConfigureAwait(true);

        _mediaSignal.DidNotReceiveWithAnyArgs().Signal(default, default, default);
    }

    [Fact]
    public async Task Sweep_FailsPendingJobsOfNeedsReloginAccounts()
    {
        Guid relogin = this.Register(ChannelAccountState.NeedsRelogin);
        OutboundJobRecord job = TestData.Job(_organization, relogin);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, relogin, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([job]);

        await _supervisor.SweepAsync(default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "account_not_active", null, Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().ReclaimStaleOutboundJobsAsync(default, default, default, default, default, default);
    }

    [Fact]
    public async Task Notification_ForUnmanagedAccount_IsIgnored()
    {
        _ = this.Register(ChannelAccountState.Active);
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _dispatcher.WhenIdleAsync().ConfigureAwait(true);
        _jobs.ClearReceivedCalls();
        Guid stranger = Guid.CreateVersion7();

        await _supervisor.OnNotificationAsync("nx_omni_outbound", $"{_organization.Value}:{Guid.CreateVersion7()}:{stranger}", default).ConfigureAwait(true);
        await _dispatcher.WhenIdleAsync().ConfigureAwait(true);

        _ = _jobs.DidNotReceiveWithAnyArgs().ReclaimStaleOutboundJobsAsync(default, default, default, default, default, default);
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("a:b")]
    [InlineData("a:b:c")]
    public async Task Notification_MalformedPayload_IsIgnored(string payload)
    {
        _ = this.Register(ChannelAccountState.Active);
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _dispatcher.WhenIdleAsync().ConfigureAwait(true);
        _jobs.ClearReceivedCalls();

        await _supervisor.OnNotificationAsync("nx_omni_outbound", payload, default).ConfigureAwait(true);
        await _dispatcher.WhenIdleAsync().ConfigureAwait(true);

        _ = _jobs.DidNotReceiveWithAnyArgs().ReclaimStaleOutboundJobsAsync(default, default, default, default, default, default);
    }

    [Fact]
    public async Task Notification_ForManagedAccount_SignalsWithoutAwaitingTheSend()
    {
        Guid active = this.Register(ChannelAccountState.Active);
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int claims = 0;
        _ = _jobs.ClaimOutboundJobsAsync(_organization, active, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (Interlocked.Increment(ref claims) == 1)
            {
                entered.SetResult();
                return release.Task.ContinueWith(static _ => s_none, TaskScheduler.Default);
            }

            return Task.FromResult(s_none);
        });
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await entered.Task.ConfigureAwait(true);

        Task handled = _supervisor.OnNotificationAsync("nx_omni_outbound", $"{_organization.Value}:{Guid.CreateVersion7()}:{active}", default);

        Assert.True(handled.IsCompletedSuccessfully);
        release.SetResult();
        await _dispatcher.WhenIdleAsync().ConfigureAwait(true);
        Assert.Equal(2, Volatile.Read(ref claims));
    }

    [Fact]
    public async Task SweepItemFailure_DoesNotStopTheRestOfTheSweep()
    {
        Guid broken = Guid.CreateVersion7();
        Guid healthy = this.Register(ChannelAccountState.Active);
        _ = _registry.ListRegisteredChannelAccountsAsync(ChannelKind.FacebookPage, Arg.Any<CancellationToken>())
            .Returns([(_organization, broken), (_organization, healthy)]);
        _ = _accounts.GetChannelAccountAsync(_organization, broken, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("boom"));

        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _dispatcher.WhenIdleAsync().ConfigureAwait(true);

        _ = _jobs.Received(1).ReclaimStaleOutboundJobsAsync(_organization, healthy, Arg.Any<TimeSpan>(), Arg.Any<TimeSpan>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    private Guid Register(ChannelAccountState state)
    {
        Guid id = Guid.CreateVersion7();
        _registered.Add((_organization, id));
        _ = _registry.ListRegisteredChannelAccountsAsync(ChannelKind.FacebookPage, Arg.Any<CancellationToken>()).Returns([.. _registered]);
        _ = _accounts.GetChannelAccountAsync(_organization, id, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, id, state));
        return id;
    }
}
