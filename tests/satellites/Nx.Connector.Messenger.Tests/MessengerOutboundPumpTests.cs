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
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Outbound;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.Runtime;
using Xunit;

namespace Nx.Connector.Messenger.Tests;

public sealed class MessengerOutboundPumpTests
{
    private static readonly IReadOnlyList<OutboundJobRecord> s_none = [];

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly AccountPassPump<OrganizationId> _dispatcher;

    public MessengerOutboundPumpTests()
    {
        MessengerOutboundSender sender = new(
            _jobs,
            Substitute.For<IChannelAccountStore>(),
            Substitute.For<IMessengerGraphClient>(),
            TestData.Options(),
            new FakeTimeProvider(),
            NullLogger.Instance);
        _dispatcher = new AccountPassPump<OrganizationId>(sender.ProcessAccountAsync, static (_, _) => { });
    }

    [Fact]
    public async Task SignalBurst_CoalescesIntoOneFollowUpPass()
    {
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int claims = 0;
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (Interlocked.Increment(ref claims) == 1)
            {
                entered.SetResult();
                return release.Task.ContinueWith(static _ => s_none, TaskScheduler.Default);
            }

            return Task.FromResult(s_none);
        });

        _dispatcher.Signal(_organization, _account, default);
        await entered.Task.ConfigureAwait(true);
        for (int i = 0; i < 5; i++)
        {
            _dispatcher.Signal(_organization, _account, default);
        }

        release.SetResult();
        await _dispatcher.WhenIdleAsync().ConfigureAwait(true);

        Assert.Equal(2, Volatile.Read(ref claims));
    }

    [Fact]
    public async Task PassFault_IsSwallowedAndNextSignalStillRuns()
    {
        _ = _jobs.ReclaimStaleOutboundJobsAsync(_organization, _account, Arg.Any<TimeSpan>(), Arg.Any<TimeSpan>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("boom"));
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(s_none);

        _dispatcher.Signal(_organization, _account, default);
        await _dispatcher.WhenIdleAsync().ConfigureAwait(true);
        _ = _jobs.DidNotReceiveWithAnyArgs().ClaimOutboundJobsAsync(default, default, default, default);

        _ = _jobs.ReclaimStaleOutboundJobsAsync(_organization, _account, Arg.Any<TimeSpan>(), Arg.Any<TimeSpan>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new OutboundReclaimResult(0, 0));
        _dispatcher.Signal(_organization, _account, default);
        await _dispatcher.WhenIdleAsync().ConfigureAwait(true);

        _ = _jobs.Received(1).ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Signal_DoesNotAwaitTheSend()
    {
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(callInfo =>
        {
            _ = entered.TrySetResult();
            return release.Task.ContinueWith(static _ => s_none, TaskScheduler.Default);
        });

        _dispatcher.Signal(_organization, _account, default);
        await entered.Task.ConfigureAwait(true);
        _dispatcher.Signal(_organization, _account, default);

        Task idle = _dispatcher.WhenIdleAsync();
        Assert.False(idle.IsCompleted);
        release.SetResult();
        await idle.ConfigureAwait(true);
    }
}
