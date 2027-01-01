// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence.Identity;
using Nx.Domain.Identifiers;
using Nx.Host.Omnichannel;
using Xunit;

namespace Nx.Host.Tests.Omnichannel;

public sealed class OmnichannelRoutingWorkerTests
{
    private static readonly OrganizationId s_first = new(Guid.Parse("01930000-0000-7000-8000-00000000e001"));
    private static readonly OrganizationId s_second = new(Guid.Parse("01930000-0000-7000-8000-00000000e002"));

    [Fact]
    public async Task Sweep_WhenOneOrganizationFails_StillDrainsTheQueueOfTheNext()
    {
        IOrganizationDirectory organizations = Substitute.For<IOrganizationDirectory>();
        _ = organizations.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<OrganizationId>>([s_first, s_second]));
        IRoutingService routing = Substitute.For<IRoutingService>();
        _ = routing.DrainQueueAsync(s_first, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("store down"));
        OmnichannelRoutingWorker worker = new(organizations, routing, TimeProvider.System, TimeSpan.FromSeconds(15), NullLogger.Instance);

        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await routing.Received(1).DrainQueueAsync(s_second, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }
}
