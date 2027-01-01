// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Polls;
using Nx.Host.Omnichannel;
using Nx.Host.Tests.Fixtures;
using Xunit;

namespace Nx.Host.Tests.Omnichannel;

public sealed class ConnectorActionExpiryWorkerTests
{
    private static readonly OrganizationId s_first = new(Guid.Parse("01930000-0000-7000-8000-00000000e001"));
    private static readonly OrganizationId s_second = new(Guid.Parse("01930000-0000-7000-8000-00000000e002"));

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
    private readonly IChannelFriendRequestStore _friends = Substitute.For<IChannelFriendRequestStore>();
    private readonly IChannelPollActionStore _pollActions = Substitute.For<IChannelPollActionStore>();
    private readonly CapturingLogger _logger = new();

    [Fact]
    public async Task Pass_ExpiresFriendCommandsAndPollActsOfEveryOrganization_WithoutAFilter()
    {
        await this.Create().RunPassAsync(CancellationToken.None).ConfigureAwait(true);

        DateTimeOffset createdBefore = _time.GetUtcNow() - ChannelPollActionPolicy.CommandLifetime - ChannelPollActionPolicy.ExpiryGrace;
        foreach (OrganizationId organization in new[] { s_first, s_second })
        {
            _ = await _friends.Received(1).ExpireStaleAsync(
                organization,
                null,
                _time.GetUtcNow(),
                ChannelFriendRequestPolicy.CommandLifetime,
                ChannelFriendRequestPolicy.ExpiryGrace,
                Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await _pollActions.Received(1).ExpireAsync(organization, null, createdBefore, _time.GetUtcNow(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Pass_WhenTheFriendExpiryFails_StillExpiresThePollActs_AndTheNextOrganization()
    {
        _ = _friends.ExpireStaleAsync(s_first, Arg.Any<Guid?>(), Arg.Any<DateTimeOffset>(), Arg.Any<TimeSpan>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("store down"));

        await this.Create().RunPassAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await _pollActions.Received(1).ExpireAsync(s_first, null, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _friends.Received(1).ExpireStaleAsync(s_second, null, Arg.Any<DateTimeOffset>(), Arg.Any<TimeSpan>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        string entry = Assert.Single(_logger.Entries);
        Assert.Contains("connector action expiry failed", entry, StringComparison.Ordinal);
        Assert.Contains("Action=friend_request", entry, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pass_WhenThePollExpiryFails_LogsItAsThat_AndStillSweepsTheNext()
    {
        _ = _pollActions.ExpireAsync(s_first, Arg.Any<Guid?>(), Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("store down"));

        await this.Create().RunPassAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await _pollActions.Received(1).ExpireAsync(s_second, null, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Contains("Action=poll_action", Assert.Single(_logger.Entries), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_PassesAtStart_AndThenEveryInterval()
    {
        using CancellationTokenSource stop = new();

        Task run = this.Create().RunAsync(stop.Token);

        _ = await _pollActions.Received(1).ExpireAsync(s_first, null, Arg.Any<DateTimeOffset>(), _time.GetUtcNow(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _pollActions.ClearReceivedCalls();
        _time.Advance(TimeSpan.FromSeconds(14));
        Assert.Empty(_pollActions.ReceivedCalls());

        TaskCompletionSource secondPass = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _pollActions.ExpireAsync(s_second, Arg.Any<Guid?>(), Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = secondPass.TrySetResult();
                return Task.FromResult(0);
            });
        _time.Advance(TimeSpan.FromSeconds(1));
        await secondPass.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        await stop.CancelAsync().ConfigureAwait(true);
        await run.ConfigureAwait(true);
    }

    private ConnectorActionExpiryWorker Create()
        => new(
            static _ => Task.FromResult<IReadOnlyList<OrganizationId>>([s_first, s_second]),
            _friends,
            _pollActions,
            _time,
            TimeSpan.FromSeconds(15),
            _logger);
}
