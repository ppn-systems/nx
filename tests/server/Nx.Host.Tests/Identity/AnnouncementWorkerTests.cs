// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Identity;
using Nx.Domain.Identifiers;
using Nx.Host.Announcements;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Nx.Host.Tests.Identity;

public sealed class AnnouncementWorkerTests
{
    private readonly IAnnouncementService _service = Substitute.For<IAnnouncementService>();
    private readonly OrganizationId _first = OrganizationId.NewVersion7();
    private readonly OrganizationId _second = OrganizationId.NewVersion7();

    private AnnouncementWorker Worker()
        => new(_service, _ => Task.FromResult<IReadOnlyList<OrganizationId>>([_first, _second]), new FakeTimeProvider(), NullLogger.Instance);

    [Fact]
    public async Task AFailingOrganization_DoesNotStopTheOthers()
    {
        _ = _service.ProcessDueAsync(_first, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("down"));

        await this.Worker().RunPassAsync(CancellationToken.None).ConfigureAwait(true);

        await _service.Received(1).ProcessDueAsync(_second, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Run_PassesAtOnce_SoThatWhatCameDueWhileTheHostWasDownIsHandled()
    {
        using CancellationTokenSource stop = new();

        Task run = this.Worker().RunAsync(stop.Token);
        await _service.Received(1).ProcessDueAsync(_first, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        await stop.CancelAsync().ConfigureAwait(true);
        await run.ConfigureAwait(true);
    }
}
