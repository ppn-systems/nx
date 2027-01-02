// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Satellites.Runtime.Commands;
using Nx.Satellites.TestDoubles;
using Xunit;

namespace Nx.Satellites.Runtime.Tests;

/// <summary>The loop of connector commands, for a platform that no connector has.</summary>
public sealed class ConnectorCommandPumpTests
{
    private const ChannelKind MadeUpPlatform = (ChannelKind)200;

    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(10);

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly IConnectorCommandStore _store = Substitute.For<IConnectorCommandStore>();

    [Fact]
    public async Task ACommandStillRunning_IsRunOnce_AndDrained()
    {
        ConnectorCommandRecord command = this.Command();
        this.Claims(new ConnectorCommandClaim([command], 0), new ConnectorCommandClaim([], 0));
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<Guid> handled = [];
        ConnectorCommandPump pump = this.Pump((claimed, _) =>
        {
            handled.Add(claimed.Id);
            return release.Task;
        });

        await pump.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);
        await pump.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);
        Task idle = pump.WhenIdleAsync();
        Assert.False(idle.IsCompleted);
        release.SetResult();
        await idle.WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Equal([command.Id], handled);
        await _store.DidNotReceiveWithAnyArgs().ReleaseConnectorCommandAsync(default, default, default).ConfigureAwait(true);
        await _store.DidNotReceiveWithAnyArgs().UpdateConnectorCommandAsync(default, default, default, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task AStop_GivesBackTheCommandThatDidNothingYet_AndTheOneThatDidNotStart()
    {
        ConnectorCommandRecord started = this.Command();
        ConnectorCommandRecord unstarted = this.Command();
        this.Claims(new ConnectorCommandClaim([started, unstarted], 0));
        using CancellationTokenSource stop = new();
        List<Guid> handled = [];
        ConnectorCommandPump pump = this.Pump(async (claimed, ct) =>
        {
            handled.Add(claimed.Id);

            // The stop arrives while the command still waits for its turn.
            await stop.CancelAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        });

        await pump.ProcessOrganizationAsync(_organization, stop.Token).ConfigureAwait(true);
        await pump.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);
        await pump.ProcessOrganizationAsync(_organization, stop.Token).ConfigureAwait(true);

        Assert.Equal([started.Id], handled);
        await _store.Received(1).ReleaseConnectorCommandAsync(_organization, started.Id, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await _store.Received(1).ReleaseConnectorCommandAsync(_organization, unstarted.Id, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await _store.DidNotReceiveWithAnyArgs().UpdateConnectorCommandAsync(default, default, default, default!, default).ConfigureAwait(true);
        _ = await _store.ReceivedWithAnyArgs(1).ClaimConnectorCommandsAsync(default, default, default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task AHandlerThatThrows_EndsItsCommandAsFailed_AndTheNextStillRuns()
    {
        ConnectorCommandRecord broken = this.Command();
        ConnectorCommandRecord next = this.Command();
        this.Claims(new ConnectorCommandClaim([broken, next], 1));
        CapturingLogger logger = new();
        List<Guid> handled = [];
        ConnectorCommandPump pump = new(
            _store,
            MadeUpPlatform,
            (claimed, _) =>
            {
                handled.Add(claimed.Id);
                return claimed.Id == broken.Id ? throw new InvalidOperationException("provider text") : Task.CompletedTask;
            },
            new FakeTimeProvider(),
            logger);

        await pump.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);
        await pump.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Equal([broken.Id, next.Id], handled);
        await _store.Received(1)
            .UpdateConnectorCommandAsync(_organization, broken.Id, ConnectorCommandState.Failed, "{\"status\":\"failed\",\"reason\":\"internal_error\"}", Arg.Any<CancellationToken>())
            .ConfigureAwait(true);
        _ = Assert.Single(_store.ReceivedCalls(), static c => c.GetMethodInfo().Name == nameof(IConnectorCommandStore.UpdateConnectorCommandAsync));
        Assert.Contains(logger.Lines, static line => line.Contains("crashed (InvalidOperationException)", StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Lines, static line => line.Contains("provider text", StringComparison.Ordinal));
    }

    private ConnectorCommandPump Pump(Func<ConnectorCommandRecord, CancellationToken, Task> handle)
        => new(_store, MadeUpPlatform, handle, new FakeTimeProvider(), NullLogger.Instance);

    private void Claims(ConnectorCommandClaim first, params ConnectorCommandClaim[] then)
        => _store.ClaimConnectorCommandsAsync(_organization, MadeUpPlatform, 10, TimeSpan.FromSeconds(60), Arg.Any<CancellationToken>())
            .Returns(first, then);

    private ConnectorCommandRecord Command()
        => new()
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            ChannelKind = MadeUpPlatform,
            Kind = ConnectorCommandKind.Recall,
            State = ConnectorCommandState.Running,
            RequestedByMemberId = MemberId.NewVersion7(),
            PayloadJson = "{}",
            ExpiresAt = DateTimeOffset.UnixEpoch,
        };
}
