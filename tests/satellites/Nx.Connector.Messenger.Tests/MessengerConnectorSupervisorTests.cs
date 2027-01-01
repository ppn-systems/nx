// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Inbound;
using Nx.Connector.Messenger.Outbound;
using Nx.Connector.Messenger.Runtime;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Messaging;
using Xunit;

namespace Nx.Connector.Messenger.Tests;

public sealed class MessengerConnectorSupervisorTests
{
    private static readonly IReadOnlyList<OutboundJobRecord> s_none = [];

    private readonly List<(OrganizationId, Guid)> _registered = [];
    private readonly List<ChannelAccountRecord> _accountsOfOrganization = [];
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly IChannelRegistryStore _registry = Substitute.For<IChannelRegistryStore>();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly IMessengerMediaSignal _mediaSignal = Substitute.For<IMessengerMediaSignal>();
    private readonly IPostgresNotificationListener _listener = Substitute.For<IPostgresNotificationListener>();
    private readonly MessengerConnectorSupervisor _supervisor;

    public MessengerConnectorSupervisorTests()
    {
        FakeTimeProvider time = new();
        MessengerOutboundDelivery sender = new(_jobs, _accounts, Substitute.For<IMessengerGraphClient>(), TestData.Options(), time, NullLogger.Instance, TestData.MediaGate);
        _supervisor = new MessengerConnectorSupervisor(
            _registry,
            _accounts,
            _listener,
            sender,
            _mediaSignal,
            TimeSpan.FromSeconds(30),
            time,
            NullLogger.Instance);
        _ = _jobs.ClaimOutboundJobsAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(s_none);
    }

    [Fact]
    public async Task Run_NeverRunsTwoSweepsAtOnce()
    {
        Func<CancellationToken, Task>? catchUp = null;
        IPostgresNotificationListener listener = Substitute.For<IPostgresNotificationListener>();
        _ = listener.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<Func<string, string, CancellationToken, Task>>(), Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                catchUp = call.Arg<Func<CancellationToken, Task>>();
                return Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>());
            });
        TaskCompletionSource<IReadOnlyList<(OrganizationId, Guid)>> registered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _registry.ListRegisteredChannelAccountsAsync(ChannelKind.FacebookPage, Arg.Any<CancellationToken>()).Returns(registered.Task);
        FakeTimeProvider time = new();
        MessengerOutboundDelivery sender = new(_jobs, _accounts, Substitute.For<IMessengerGraphClient>(), TestData.Options(), time, NullLogger.Instance, TestData.MediaGate);
        MessengerConnectorSupervisor supervisor = new(_registry, _accounts, listener, sender, _mediaSignal, TimeSpan.FromSeconds(30), time, NullLogger.Instance);
        using CancellationTokenSource cts = new();

        Task run = supervisor.RunAsync(cts.Token);
        Task first = catchUp!(cts.Token);
        Task second = catchUp(cts.Token);

        _ = _registry.Received(1).ListRegisteredChannelAccountsAsync(ChannelKind.FacebookPage, Arg.Any<CancellationToken>());

        registered.SetResult([]);
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        _ = _registry.Received(2).ListRegisteredChannelAccountsAsync(ChannelKind.FacebookPage, Arg.Any<CancellationToken>());
        await cts.CancelAsync().ConfigureAwait(true);
        await run.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
    }

    [Fact]
    public async Task Sweep_SignalsOnlyActiveFacebookAccounts()
    {
        Guid active = this.Register(ChannelAccountState.Active);
        Guid relogin = this.Register(ChannelAccountState.NeedsRelogin);
        Guid degraded = this.Register(ChannelAccountState.Degraded);

        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _supervisor.OutboundPump.WhenIdleAsync().ConfigureAwait(true);

        _ = _registry.Received(1).ListRegisteredChannelAccountsAsync(ChannelKind.FacebookPage, Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).ClaimOutboundJobsAsync(_organization, active, Arg.Is<OutboundTakeBack>(static t => t.InactiveReason == null), Arg.Any<int>(), Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceive().ClaimOutboundJobsAsync(_organization, relogin, Arg.Is<OutboundTakeBack>(static t => t.InactiveReason == null), Arg.Any<int>(), Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceive().ClaimOutboundJobsAsync(_organization, degraded, Arg.Is<OutboundTakeBack>(static t => t.InactiveReason == null), Arg.Any<int>(), Arg.Any<CancellationToken>());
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
    public async Task Run_ListensForMediaAndOutboundNotices_NotForEveryInboundEvent()
    {
        using CancellationTokenSource cts = new();
        IReadOnlyList<string>? channels = null;
        _ = _listener.RunAsync(default!, default!, default!, default).ReturnsForAnyArgs(call =>
        {
            channels = call.Arg<IReadOnlyList<string>>();
            return Task.CompletedTask;
        });

        Task run = _supervisor.RunAsync(cts.Token);
        await cts.CancelAsync().ConfigureAwait(true);
        await run.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Equal(["nx_omni_outbound", "nx_omni_media"], channels);
    }

    [Theory]
    [InlineData(ChannelAccountState.Active)]
    [InlineData(ChannelAccountState.NeedsRelogin)]
    [InlineData(ChannelAccountState.Degraded)]
    public async Task MediaNotification_SignalsOnlyTheNamedAccount(ChannelAccountState state)
    {
        Guid named = this.Register(state);
        _ = this.Register(ChannelAccountState.Active);
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        _mediaSignal.ClearReceivedCalls();

        await _supervisor.OnNotificationAsync("nx_omni_media", $"{_organization.Value}:{Guid.CreateVersion7()}:{named}", default).ConfigureAwait(true);

        _mediaSignal.ReceivedWithAnyArgs(1).Signal(default, default, default);
        _mediaSignal.Received(1).Signal(_organization, named, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MediaNotification_OfAnAccountThatIsNotServed_CausesNoWork()
    {
        Guid mine = this.Register(ChannelAccountState.Active);
        Guid disabled = this.Register(ChannelAccountState.Disabled);
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        _mediaSignal.ClearReceivedCalls();

        // An account of another platform, a disabled one, and an organization that does not own the account.
        foreach (string payload in (string[])
            [
                $"{_organization.Value}:{Guid.CreateVersion7()}:{Guid.CreateVersion7()}",
                $"{_organization.Value}:{Guid.CreateVersion7()}:{disabled}",
                $"{Guid.CreateVersion7()}:{Guid.CreateVersion7()}:{mine}",
            ])
        {
            await _supervisor.OnNotificationAsync("nx_omni_media", payload, default).ConfigureAwait(true);
        }

        _mediaSignal.DidNotReceiveWithAnyArgs().Signal(default, default, default);
    }

    [Fact]
    public async Task InboundEventNotice_CausesNoWork()
    {
        Guid mine = this.Register(ChannelAccountState.Active);
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        _mediaSignal.ClearReceivedCalls();

        await _supervisor.OnNotificationAsync("nx_omni_inbound", $"{_organization.Value}:{Guid.CreateVersion7()}:{mine}", default).ConfigureAwait(true);

        _mediaSignal.DidNotReceiveWithAnyArgs().Signal(default, default, default);
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("not-a-guid:also-not")]
    [InlineData("a:b:c")]
    public async Task MediaNotification_MalformedPayload_IsIgnored(string payload)
    {
        _ = this.Register(ChannelAccountState.Active);
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        _mediaSignal.ClearReceivedCalls();

        await _supervisor.OnNotificationAsync("nx_omni_media", payload, default).ConfigureAwait(true);

        _mediaSignal.DidNotReceiveWithAnyArgs().Signal(default, default, default);
    }

    [Fact]
    public async Task Sweep_FailsPendingJobsOfNeedsReloginAccounts()
    {
        Guid relogin = this.Register(ChannelAccountState.NeedsRelogin);
        OutboundJobRecord job = TestData.Job(_organization, relogin);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, relogin, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job]);

        await _supervisor.SweepAsync(default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobsAsync(
            _organization,
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(job.Id)),
            "account_not_active",
            Arg.Any<CancellationToken>());

        // Stale claims of the account are failed with the same reason, and nothing is requeued.
        _ = _jobs.Received(1).ClaimOutboundJobsAsync(
            _organization,
            relogin,
            Arg.Is<OutboundTakeBack>(static t => t.ClaimLease == OutboundDeliveryPolicy.ClaimLease && t.SendLease == OutboundDeliveryPolicy.SendLease && t.InactiveReason == "account_not_active"),
            Arg.Is<int>(static n => n > 0),
            Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceive().ClaimOutboundJobsAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Is<OutboundTakeBack>(static t => t.InactiveReason == null), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Notification_ForUnmanagedAccount_IsIgnored()
    {
        _ = this.Register(ChannelAccountState.Active);
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _supervisor.OutboundPump.WhenIdleAsync().ConfigureAwait(true);
        _jobs.ClearReceivedCalls();
        Guid stranger = Guid.CreateVersion7();

        await _supervisor.OnNotificationAsync("nx_omni_outbound", $"{_organization.Value}:{Guid.CreateVersion7()}:{stranger}", default).ConfigureAwait(true);
        await _supervisor.OutboundPump.WhenIdleAsync().ConfigureAwait(true);

        _ = _jobs.DidNotReceive().ClaimOutboundJobsAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Is<OutboundTakeBack>(static t => t.InactiveReason == null), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("a:b")]
    [InlineData("a:b:c")]
    public async Task Notification_MalformedPayload_IsIgnored(string payload)
    {
        _ = this.Register(ChannelAccountState.Active);
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _supervisor.OutboundPump.WhenIdleAsync().ConfigureAwait(true);
        _jobs.ClearReceivedCalls();

        await _supervisor.OnNotificationAsync("nx_omni_outbound", payload, default).ConfigureAwait(true);
        await _supervisor.OutboundPump.WhenIdleAsync().ConfigureAwait(true);

        _ = _jobs.DidNotReceive().ClaimOutboundJobsAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Is<OutboundTakeBack>(static t => t.InactiveReason == null), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Notification_ForManagedAccount_SignalsWithoutAwaitingTheSend()
    {
        Guid active = this.Register(ChannelAccountState.Active);
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int claims = 0;
        _ = _jobs.ClaimOutboundJobsAsync(_organization, active, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(_ =>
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
        await _supervisor.OutboundPump.WhenIdleAsync().ConfigureAwait(true);
        Assert.Equal(2, Volatile.Read(ref claims));
    }

    [Fact]
    public async Task SweepItemFailure_DoesNotStopTheRestOfTheSweep()
    {
        OrganizationId brokenOrganization = OrganizationId.NewVersion7();
        Guid broken = Guid.CreateVersion7();
        Guid healthy = this.Register(ChannelAccountState.Active);
        _ = _registry.ListRegisteredChannelAccountsAsync(ChannelKind.FacebookPage, Arg.Any<CancellationToken>())
            .Returns([(brokenOrganization, broken), (_organization, healthy)]);
        _ = _accounts.ListChannelAccountsAsync(brokenOrganization, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("boom"));

        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _supervisor.OutboundPump.WhenIdleAsync().ConfigureAwait(true);

        _ = _jobs.Received(1).ClaimOutboundJobsAsync(_organization, healthy, Arg.Is<OutboundTakeBack>(static t => t.InactiveReason == null), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sweep_ManyAccountsOfOneOrganization_ReadsAccountsWithOneListCall()
    {
        Guid[] ids = [this.Register(ChannelAccountState.Active), this.Register(ChannelAccountState.Active), this.Register(ChannelAccountState.Active), this.Register(ChannelAccountState.Active)];

        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _supervisor.OutboundPump.WhenIdleAsync().ConfigureAwait(true);

        _ = _accounts.Received(1).ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>());
        _ = _accounts.DidNotReceiveWithAnyArgs().GetChannelAccountAsync(default, default, default);
        foreach (Guid id in ids)
        {
            _mediaSignal.Received(1).Signal(_organization, id, Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task Sweep_FailedOrganizationListing_KeepsPreviouslyManagedAccountsRoutable()
    {
        Guid active = this.Register(ChannelAccountState.Active);
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _supervisor.OutboundPump.WhenIdleAsync().ConfigureAwait(true);
        _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("boom"));
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _supervisor.OutboundPump.WhenIdleAsync().ConfigureAwait(true);
        _jobs.ClearReceivedCalls();

        await _supervisor.OnNotificationAsync("nx_omni_outbound", $"{_organization.Value}:{Guid.CreateVersion7()}:{active}", default).ConfigureAwait(true);
        await _supervisor.OutboundPump.WhenIdleAsync().ConfigureAwait(true);

        _ = _jobs.Received(1).ClaimOutboundJobsAsync(_organization, active, Arg.Is<OutboundTakeBack>(static t => t.InactiveReason == null), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sweep_StampsTheAccountsItHandles_OncePerOrganization_AndNotADisabledOne()
    {
        Guid active = this.Register(ChannelAccountState.Active);
        Guid relogin = this.Register(ChannelAccountState.NeedsRelogin);
        Guid disabled = this.Register(ChannelAccountState.Disabled);
        List<(OrganizationId Organization, Guid[] Ids)> stamps = this.RecordStamps();

        await _supervisor.SweepAsync(default).ConfigureAwait(true);

        (OrganizationId organization, Guid[] ids) = Assert.Single(stamps);
        Assert.Equal(_organization, organization);
        Assert.Equal([active, relogin], ids);
        Assert.DoesNotContain(disabled, ids);
    }

    [Fact]
    public async Task Sweep_FailingStamp_StampsTheOtherOrganizations_AndStillHandlesTheAccounts()
    {
        Guid mine = this.Register(ChannelAccountState.Active);
        OrganizationId other = OrganizationId.NewVersion7();
        Guid theirs = Guid.CreateVersion7();
        _ = _registry.ListRegisteredChannelAccountsAsync(ChannelKind.FacebookPage, Arg.Any<CancellationToken>())
            .Returns([(_organization, mine), (other, theirs)]);
        _ = _accounts.ListChannelAccountsAsync(other, Arg.Any<CancellationToken>()).Returns([TestData.Account(other, theirs)]);
        _ = _accounts.MarkChannelAccountsServedAsync(_organization, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("boom"));

        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _supervisor.OutboundPump.WhenIdleAsync().ConfigureAwait(true);

        _ = _accounts.Received(1).MarkChannelAccountsServedAsync(other, Arg.Is<IReadOnlyList<Guid>>(ids => ids.Count == 1 && ids[0] == theirs), Arg.Any<CancellationToken>());
        _mediaSignal.Received(1).Signal(_organization, mine, Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).ClaimOutboundJobsAsync(_organization, mine, Arg.Is<OutboundTakeBack>(static t => t.InactiveReason == null), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    private List<(OrganizationId Organization, Guid[] Ids)> RecordStamps()
    {
        List<(OrganizationId Organization, Guid[] Ids)> stamps = [];
        _ = _accounts.MarkChannelAccountsServedAsync(Arg.Any<OrganizationId>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                stamps.Add((call.Arg<OrganizationId>(), [.. call.Arg<IReadOnlyList<Guid>>()]));
                return Task.CompletedTask;
            });
        return stamps;
    }

    private Guid Register(ChannelAccountState state)
    {
        Guid id = Guid.CreateVersion7();
        _registered.Add((_organization, id));
        _accountsOfOrganization.Add(TestData.Account(_organization, id, state));
        _ = _registry.ListRegisteredChannelAccountsAsync(ChannelKind.FacebookPage, Arg.Any<CancellationToken>()).Returns([.. _registered]);
        _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>()).Returns([.. _accountsOfOrganization]);
        _ = _accounts.GetChannelAccountAsync(_organization, id, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, id, state));
        return id;
    }
}
