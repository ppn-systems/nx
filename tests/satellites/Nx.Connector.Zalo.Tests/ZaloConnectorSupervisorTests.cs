// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloConnectorSupervisorTests : IDisposable, IAsyncLifetime
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(15);

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IChannelRegistryStore _channelRegistry = Substitute.For<IChannelRegistryStore>();
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    private readonly IInboundEventStore _inboundEvents = Substitute.For<IInboundEventStore>();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly IMessageActionStore _actions = Substitute.For<IMessageActionStore>();
    private readonly IMessageStateStore _states = Substitute.For<IMessageStateStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IZaloClient _client = Substitute.For<IZaloClient>();
    private readonly IZaloLeaseManager _leases = Substitute.For<IZaloLeaseManager>();
    private readonly FakeTimeProvider _time = new();
    private readonly ZaloRuntimeRegistry _registry;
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
            new ZaloInboundMapper(_inboundEvents, NullLogger.Instance),
            _time,
            NullLogger.Instance);
        _registry = new ZaloRuntimeRegistry(services, _leases, 10);
        ZaloCommandProcessor commands = new(_accounts, _commands, _states, factory, _api, _protector, _registry, _time, NullLogger.Instance);
        ZaloOutboundSender sender = new(_jobs, _actions, _states, _accounts, _media, _registry, _api, _time, TimeSpan.Zero, NullLogger.Instance);
        _supervisor = new ZaloConnectorSupervisor(
            _accounts,
            _channelRegistry,
            Substitute.For<IPostgresNotificationListener>(),
            _registry,
            commands,
            sender,
            _leases,
            TimeSpan.FromMinutes(1),
            _time,
            NullLogger.Instance);

        _ = _channelRegistry.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<OrganizationId>());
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
                _ = _listening.TrySetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>());
            });
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _registry.StopAllAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);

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
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([job]);

        await _supervisor.SweepAsync(default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobsAsync(
            _organization,
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(job.Id)),
            "account_not_active",
            Arg.Any<CancellationToken>());
        _ = _leases.DidNotReceiveWithAnyArgs().TryAcquireAsync(default!, default);
        Assert.False(_registry.IsManaged(_account));
    }

    [Fact]
    public async Task Sweep_UnmanagedActiveAccount_IsStarted_AndItsJobsAreNotFailedByTheDrain()
    {
        _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>())
            .Returns([TestData.Account(_organization, _account)]);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account));
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<OutboundJobRecord>());

        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await this.WaitUntilSettledAsync().ConfigureAwait(true);

        Assert.True(_registry.IsManaged(_account));
        _ = _jobs.Received().ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobAsync(default, default, default!, default, default);
        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobsAsync(default, default!, default!, default);
    }

    [Fact]
    public async Task Sweep_ManagedAccounts_ReadNoAccountsAtAll()
    {
        _ = _accounts.ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>())
            .Returns([TestData.Account(_organization, _account)]);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account));
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<OutboundJobRecord>());
        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        Assert.True(_registry.IsManaged(_account));
        await this.WaitUntilSettledAsync().ConfigureAwait(true);
        _accounts.ClearReceivedCalls();

        await _supervisor.SweepAsync(default).ConfigureAwait(true);
        await _supervisor.Dispatcher.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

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
        _ = _jobs.ClaimOutboundJobsAsync(_organization, Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<OutboundJobRecord>());

        await _supervisor.SweepAsync(default).ConfigureAwait(true);

        _ = _accounts.Received(1).ListChannelAccountsAsync(_organization, Arg.Any<CancellationToken>());
        _ = _accounts.DidNotReceiveWithAnyArgs().GetChannelAccountAsync(default, default, default);
        foreach (Guid id in ids)
        {
            _ = _jobs.Received(1).ClaimOutboundJobsAsync(_organization, id, Arg.Any<int>(), Arg.Any<CancellationToken>());
        }
    }

    // The first await proves the background runtime finished its account-store reads (it reached the listener);
    // the second proves the signalled pump pass has finished.
    private async Task WaitUntilSettledAsync()
    {
        await _listening.Task.WaitAsync(s_wait).ConfigureAwait(true);
        await _supervisor.Dispatcher.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);
    }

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
