// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Friends;
using Nx.Host.Omnichannel;
using Xunit;

namespace Nx.Host.Tests.Omnichannel;

public sealed class OmnichannelRoutingWorkerFriendExpiryTests
{
    private static readonly OrganizationId s_first = new(Guid.Parse("01930000-0000-7000-8000-00000000e001"));
    private static readonly OrganizationId s_second = new(Guid.Parse("01930000-0000-7000-8000-00000000e002"));

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Sweep_ExpiresFriendCommandsOfEveryOrganization_WithoutAChannelAccountFilter()
    {
        (OmnichannelRoutingWorker worker, IChannelFriendRequestStore friends) = this.Create();

        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        foreach (OrganizationId organization in new[] { s_first, s_second })
        {
            _ = await friends.Received(1).ExpireStaleAsync(
                organization,
                null,
                _time.GetUtcNow(),
                ChannelFriendRequestPolicy.CommandLifetime,
                ChannelFriendRequestPolicy.ExpiryGrace,
                Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Sweep_DrainsTheQueue_AndExpiresFriendCommands_OfEveryOrganization()
    {
        (OmnichannelRoutingWorker worker, IChannelFriendRequestStore friends, IRoutingService routing) = this.CreateWithRouting();

        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        foreach (OrganizationId organization in new[] { s_first, s_second })
        {
            _ = await routing.Received(1).DrainQueueAsync(organization, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await friends.Received(1).ExpireStaleAsync(organization, null, Arg.Any<DateTimeOffset>(), Arg.Any<TimeSpan>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Sweep_WhenTheExpiryFailsForOneOrganization_StillSweepsTheNext()
    {
        (OmnichannelRoutingWorker worker, IChannelFriendRequestStore friends) = this.Create();
        _ = friends.ExpireStaleAsync(s_first, Arg.Any<Guid?>(), Arg.Any<DateTimeOffset>(), Arg.Any<TimeSpan>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("store down"));

        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await friends.Received(1).ExpireStaleAsync(s_second, null, Arg.Any<DateTimeOffset>(), Arg.Any<TimeSpan>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private (OmnichannelRoutingWorker Worker, IChannelFriendRequestStore Friends) Create()
    {
        (OmnichannelRoutingWorker worker, IChannelFriendRequestStore friends, _) = this.CreateWithRouting();
        return (worker, friends);
    }

    private (OmnichannelRoutingWorker Worker, IChannelFriendRequestStore Friends, IRoutingService Routing) CreateWithRouting()
    {
        IChannelRegistryStore registry = Substitute.For<IChannelRegistryStore>();
        _ = registry.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<OrganizationId>>([s_first, s_second]));
        IRoutingService routing = Substitute.For<IRoutingService>();
        _ = routing.DrainQueueAsync(Arg.Any<OrganizationId>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(0));
        IChannelFriendRequestStore friends = Substitute.For<IChannelFriendRequestStore>();
        _ = friends.ExpireStaleAsync(default, default, default, default, default, default).ReturnsForAnyArgs(Task.FromResult(0));
        OmnichannelRoutingWorker worker = new(registry, routing, _time, TimeSpan.FromSeconds(15), NullLogger.Instance, friends, Substitute.For<IChannelPollActionStore>());
        return (worker, friends, routing);
    }
}
