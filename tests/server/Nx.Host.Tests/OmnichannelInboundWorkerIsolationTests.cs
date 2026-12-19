// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Host.Omnichannel;
using Nx.Host.Tests.Realtime;
using Nx.Infrastructure.Omnichannel;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>Ordering, serialisation and failure behaviour of <see cref="OmnichannelInboundWorker"/> (no database).</summary>
public sealed class OmnichannelInboundWorkerIsolationTests
{
    private static readonly IReadOnlyList<InboundEventRecord> s_empty = [];

    private readonly OrganizationId _orgA = OrganizationId.NewVersion7();
    private readonly OrganizationId _orgB = OrganizationId.NewVersion7();
    private readonly IChannelRegistryStore _registry = Substitute.For<IChannelRegistryStore>();
    private readonly IInboundEventStore _events = Substitute.For<IInboundEventStore>();
    private readonly FakeTimeProvider _time = new();
    private readonly RecordingLogger _logger = new();

    [Fact]
    public async Task ProcessOrganization_EventsOfOneBatch_AreProcessedInClaimOrder()
    {
        InboundEventRecord e1 = Event();
        InboundEventRecord e2 = Event();
        InboundEventRecord e3 = Event();
        _ = this._events.ClaimInboundEventsAsync(this._orgA, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<InboundEventRecord>>([e1, e2, e3]), Task.FromResult(s_empty));

        using OmnichannelInboundWorker worker = this.CreateWorker();
        int created = await worker.ProcessOrganizationAsync(this._orgA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(0, created);
        Received.InOrder(() =>
        {
            _ = this._events.DeadLetterInboundEventAsync(this._orgA, e1.Id, Arg.Any<string>(), Arg.Any<CancellationToken>());
            _ = this._events.DeadLetterInboundEventAsync(this._orgA, e2.Id, Arg.Any<string>(), Arg.Any<CancellationToken>());
            _ = this._events.DeadLetterInboundEventAsync(this._orgA, e3.Id, Arg.Any<string>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task ProcessOrganization_TwoCallsForTheSameOrganization_DoNotOverlap()
    {
        TaskCompletionSource<IReadOnlyList<InboundEventRecord>> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int inFlight = 0;
        int max = 0;
        int calls = 0;
        async Task<IReadOnlyList<InboundEventRecord>> Claim()
        {
            {
                int now = Interlocked.Increment(ref inFlight);
                int seen;
                while (now > (seen = Volatile.Read(ref max)) && Interlocked.CompareExchange(ref max, now, seen) != seen)
                {
                }

                try
                {
                    if (Interlocked.Increment(ref calls) == 1)
                    {
                        started.SetResult();
                        return await first.Task.ConfigureAwait(false);
                    }

                    return s_empty;
                }
                finally
                {
                    _ = Interlocked.Decrement(ref inFlight);
                }
            }
        }

        _ = this._events.ClaimInboundEventsAsync(this._orgA, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(_ => Claim());

        using OmnichannelInboundWorker worker = this.CreateWorker();
        Task<int> one = worker.ProcessOrganizationAsync(this._orgA, CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        Task<int> two = worker.ProcessOrganizationAsync(this._orgA, CancellationToken.None);

        _ = await this._events.Received(1).ClaimInboundEventsAsync(this._orgA, Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        first.SetResult(s_empty);
        _ = await one.ConfigureAwait(true);
        _ = await two.ConfigureAwait(true);

        Assert.Equal(1, Volatile.Read(ref max));
    }

    [Fact]
    public async Task ProcessOrganization_StoreThrows_PropagatesToTheCaller()
    {
        _ = this._events.ClaimInboundEventsAsync(this._orgA, Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());

        using OmnichannelInboundWorker worker = this.CreateWorker();

        _ = await Assert.ThrowsAsync<TimeoutException>(() => worker.ProcessOrganizationAsync(this._orgA, CancellationToken.None)).ConfigureAwait(true);
    }

    [Fact]
    public async Task ProcessOrganization_StoreThrowsMidBatch_StopsTheBatchAndPropagates()
    {
        InboundEventRecord e1 = Event();
        InboundEventRecord e2 = Event();
        InboundEventRecord e3 = Event();
        _ = this._events.ClaimInboundEventsAsync(this._orgA, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<InboundEventRecord>>([e1, e2, e3]), Task.FromResult(s_empty));
        _ = this._events.DeadLetterInboundEventAsync(this._orgA, e2.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());

        using OmnichannelInboundWorker worker = this.CreateWorker();

        _ = await Assert.ThrowsAsync<TimeoutException>(() => worker.ProcessOrganizationAsync(this._orgA, CancellationToken.None)).ConfigureAwait(true);
        await this._events.DidNotReceive().DeadLetterInboundEventAsync(this._orgA, e3.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Sweep_AllOrganizations_AreProcessed_AndTheSweepReturnsAfterTheLastOne()
    {
        InboundEventRecord ea = Event();
        InboundEventRecord eb = Event();
        _ = this._registry.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<OrganizationId>>([this._orgA, this._orgB]));
        _ = this._events.ClaimInboundEventsAsync(this._orgA, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<InboundEventRecord>>([ea]), Task.FromResult(s_empty));
        _ = this._events.ClaimInboundEventsAsync(this._orgB, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<InboundEventRecord>>([eb]), Task.FromResult(s_empty));

        using OmnichannelInboundWorker worker = this.CreateWorker();
        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        await this._events.Received(1).DeadLetterInboundEventAsync(this._orgA, ea.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._orgB, eb.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Sweep_FirstOrganizationClaimThrows_SkipsTheLaterOrganizations_Today()
    {
        _ = this._registry.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<OrganizationId>>([this._orgA, this._orgB]));
        _ = this._events.ClaimInboundEventsAsync(this._orgA, Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());
        _ = this._events.ClaimInboundEventsAsync(this._orgB, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(s_empty));

        using OmnichannelInboundWorker worker = this.CreateWorker();

        _ = await Assert.ThrowsAsync<TimeoutException>(() => worker.SweepAsync(CancellationToken.None)).ConfigureAwait(true);
        _ = await this._events.DidNotReceive().ClaimInboundEventsAsync(this._orgB, Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Sweep_CountsDeadLetteredEventsOncePerOrganizationPerSweep_Today()
    {
        _ = this._registry.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<OrganizationId>>([this._orgA, this._orgB]));
        _ = this._events.ClaimInboundEventsAsync(Arg.Any<OrganizationId>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(s_empty));

        using OmnichannelInboundWorker worker = this.CreateWorker();
        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);
        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await this._events.Received(2).CountDeadLetteredInboundEventsAsync(this._orgA, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this._events.Received(2).CountDeadLetteredInboundEventsAsync(this._orgB, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private static InboundEventRecord Event()
        => new()
        {
            OrganizationId = OrganizationId.NewVersion7(),
            Id = Guid.CreateVersion7(),
            ChannelAccountId = Guid.CreateVersion7(),
            ProviderEventKey = "msg:m1",
            PayloadJson = JsonSerializer.Serialize(
                new ZaloInboundPayload(99, "thread-1", "uid-1", "Khách Hàng", "m1", "c1", "chat.text", 1_800_000_000_000, false, "text", []),
                OmnichannelPayloadJsonContext.Default.ZaloInboundPayload),
            ReceivedAt = DateTimeOffset.UnixEpoch,
            Attempts = 1,
        };

    private OmnichannelInboundWorker CreateWorker()
        => new(
            this._registry,
            this._events,
            Substitute.For<IInboundMessageStore>(),
            Substitute.For<IMediaObjectStore>(),
            Substitute.For<IConversationStore>(),
            Substitute.For<IMessageStore>(),
            Substitute.For<IMessageStateStore>(),
            new CapturingListener(),
            Substitute.For<IOmnichannelRealtimeNotifier>(),
            this._time,
            TimeSpan.FromMinutes(30),
            this._logger);

    private sealed class CapturingListener : IPostgresNotificationListener
    {
        public Func<string, string, CancellationToken, Task>? OnNotification { get; private set; }

        public Func<CancellationToken, Task>? OnConnected { get; private set; }

        public Task RunAsync(
            IReadOnlyList<string> channels,
            Func<string, string, CancellationToken, Task> onNotification,
            Func<CancellationToken, Task> onConnected,
            CancellationToken ct)
        {
            this.OnNotification = onNotification;
            this.OnConnected = onConnected;
            return Task.Delay(Timeout.Infinite, ct);
        }
    }
}
