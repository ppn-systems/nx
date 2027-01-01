// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Routing;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Assignment;

/// <summary>Direct tests of <see cref="AgentAvailabilitySessionService"/>.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class AgentAvailabilitySessionServiceTests
{
    [Fact]
    public async Task ListAsync_MapsRows()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.Routing.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>()).Returns(new ListAgentAvailabilityOutcome(
            OpStatus.Ok,
            [new AgentAvailabilitySnapshot(SessionHarness.Me, AgentAvailability.Away, true, 3)]));
        AgentAvailabilitySessionService service = new(socket.Routing);

        (OpStatus status, IReadOnlyList<AgentAvailabilityItem> agents) = await service.ListAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(new AgentAvailabilityItem(SessionHarness.Me, AgentAvailability.Away, true, 3), Assert.Single(agents));
    }

    [Fact]
    public async Task ListAsync_NotOk_ReturnsStatusAndNoRows()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.Routing.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>()).Returns(new ListAgentAvailabilityOutcome(
            OpStatus.Forbidden,
            [new AgentAvailabilitySnapshot(SessionHarness.Me, AgentAvailability.Away, true, 3)]));
        AgentAvailabilitySessionService service = new(socket.Routing);

        (OpStatus status, IReadOnlyList<AgentAvailabilityItem> agents) = await service.ListAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Empty(agents);
    }

    [Fact]
    public async Task SetOwnAsync_AlwaysTargetsTheCaller()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.Routing.SetAgentAvailabilityAsync(Arg.Any<Guid>(), Arg.Any<AgentAvailability>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        AgentAvailabilitySessionService service = new(socket.Routing);

        OpStatus status = await service.SetOwnAsync(AgentAvailability.Away).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = await socket.Routing.Received(1).SetAgentAvailabilityAsync(Guid.Empty, AgentAvailability.Away, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public void Subscribe_MapsSnapshotAndDisposeUnsubscribes()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        Action<AgentAvailabilitySnapshot>? captured = null;
        IDisposable inner = Substitute.For<IDisposable>();
        _ = socket.Routing.SubscribeAgentAvailabilityChanged(Arg.Any<Action<AgentAvailabilitySnapshot>>()).Returns(ci =>
        {
            captured = ci.Arg<Action<AgentAvailabilitySnapshot>>();
            return inner;
        });
        AgentAvailabilitySessionService service = new(socket.Routing);
        List<AgentAvailabilityItem> seen = [];

        IDisposable subscription = service.Subscribe(seen.Add);
        Assert.NotNull(captured);
        captured(new AgentAvailabilitySnapshot(SessionHarness.Other, AgentAvailability.Locked, false, 1));
        subscription.Dispose();

        Assert.Equal(new AgentAvailabilityItem(SessionHarness.Other, AgentAvailability.Locked, false, 1), Assert.Single(seen));
        inner.Received(1).Dispose();
    }
}
