// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Host.Omnichannel;
using Nx.Host.Tests.Realtime;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>Cutoff, throttle, batching, privacy and wiring of <see cref="InboundPayloadRedactor"/> (no database).</summary>
public sealed class InboundPayloadRedactorTests
{
    private const string Psid = "PSID-9876543210";
    private const string Key = "mid.secret-event-key";

    private readonly OrganizationId _organizationA = OrganizationId.NewVersion7();
    private readonly OrganizationId _organizationB = OrganizationId.NewVersion7();
    private readonly IInboundEventStore _events = Substitute.For<IInboundEventStore>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly RecordingLogger _logger = new();

    [Fact]
    public async Task FirstCall_RedactsEventsProcessedBeforeNowMinus24Hours()
    {
        _ = this._events.RedactProcessedInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(3);

        await this.Redactor().RedactIfDueAsync(this._organizationA, CancellationToken.None).ConfigureAwait(true);

        _ = await this._events.Received(1).RedactProcessedInboundPayloadsAsync(
            this._organizationA,
            this._time.GetUtcNow() - InboundPayloadRedactor.InboundPayloadRetention,
            InboundPayloadRedactor.BatchSize,
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(TimeSpan.FromHours(24), InboundPayloadRedactor.InboundPayloadRetention);
        LogEntry entry = Assert.Single(this._logger.Entries);
        Assert.Contains(this._organizationA.Value.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.Contains("3", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SecondCallWithinTenMinutes_DoesNotQueryTheStore()
    {
        InboundPayloadRedactor redactor = this.Redactor();
        await redactor.RedactIfDueAsync(this._organizationA, CancellationToken.None).ConfigureAwait(true);
        this._time.Advance(TimeSpan.FromMinutes(9));

        await redactor.RedactIfDueAsync(this._organizationA, CancellationToken.None).ConfigureAwait(true);

        _ = await this._events.Received(1).RedactProcessedInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task CallAfterTenMinutes_QueriesAgain()
    {
        InboundPayloadRedactor redactor = this.Redactor();
        await redactor.RedactIfDueAsync(this._organizationA, CancellationToken.None).ConfigureAwait(true);
        this._time.Advance(TimeSpan.FromMinutes(10));

        await redactor.RedactIfDueAsync(this._organizationA, CancellationToken.None).ConfigureAwait(true);

        _ = await this._events.Received(2).RedactProcessedInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task FullBatch_LoopsUntilShortBatch()
    {
        _ = this._events.RedactProcessedInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(500, 500, 3);

        await this.Redactor().RedactIfDueAsync(this._organizationA, CancellationToken.None).ConfigureAwait(true);

        _ = await this._events.Received(3).RedactProcessedInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Contains("1003", Assert.Single(this._logger.Entries).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BatchLoop_IsCappedAtTwentyBatches()
    {
        _ = this._events.RedactProcessedInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(InboundPayloadRedactor.BatchSize);

        await this.Redactor().RedactIfDueAsync(this._organizationA, CancellationToken.None).ConfigureAwait(true);

        _ = await this._events.Received(20).RedactProcessedInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task OrganizationsAreThrottledIndependently()
    {
        InboundPayloadRedactor redactor = this.Redactor();
        await redactor.RedactIfDueAsync(this._organizationA, CancellationToken.None).ConfigureAwait(true);

        await redactor.RedactIfDueAsync(this._organizationB, CancellationToken.None).ConfigureAwait(true);

        _ = await this._events.Received(1).RedactProcessedInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this._events.Received(1).RedactProcessedInboundPayloadsAsync(this._organizationB, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task StoreFailure_IsSwallowed_AndLogged_WithoutPayloadOrPsid()
    {
        _ = this._events.RedactProcessedInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException("db timeout"));

        await this.Redactor().RedactIfDueAsync(this._organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.NotEmpty(this._logger.Entries);
        foreach (LogEntry entry in this._logger.Entries)
        {
            Assert.DoesNotContain(Psid, entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(Key, entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("db timeout", entry.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task DeadLetteredEvents_AreRedactedAfter14Days_InTheSamePass_AndCountedApart()
    {
        _ = this._events.RedactProcessedInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(3);
        _ = this._events.RedactDeadLetteredInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(500, 7);
        InboundPayloadRedactor redactor = this.Redactor();

        await redactor.RedactIfDueAsync(this._organizationA, CancellationToken.None).ConfigureAwait(true);
        await redactor.RedactIfDueAsync(this._organizationA, CancellationToken.None).ConfigureAwait(true);

        _ = await this._events.Received(2).RedactDeadLetteredInboundPayloadsAsync(
            this._organizationA,
            this._time.GetUtcNow() - TimeSpan.FromDays(14),
            InboundPayloadRedactor.BatchSize,
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Collection(
            this._logger.Entries,
            processed => Assert.EndsWith($"processed inbound event payloads: organization {this._organizationA.Value}, count 3.", processed.Message, StringComparison.Ordinal),
            dead => Assert.EndsWith($"dead-lettered inbound event payloads: organization {this._organizationA.Value}, count 507.", dead.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProcessedRedactionFailure_DoesNotStopTheDeadLetteredOne()
    {
        _ = this._events.RedactProcessedInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException("db timeout"));
        _ = this._events.RedactDeadLetteredInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(2);

        await this.Redactor().RedactIfDueAsync(this._organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Contains(this._logger.Entries, entry => entry.Message.EndsWith($"dead-lettered inbound event payloads: organization {this._organizationA.Value}, count 2.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeadLetteredRedactionFailure_DoesNotLoseTheProcessedCount()
    {
        _ = this._events.RedactProcessedInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(4);
        _ = this._events.RedactDeadLetteredInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException("db timeout"));

        await this.Redactor().RedactIfDueAsync(this._organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Contains(this._logger.Entries, entry => entry.Message.EndsWith($"processed inbound event payloads: organization {this._organizationA.Value}, count 4.", StringComparison.Ordinal));
        Assert.All(this._logger.Entries, static entry => Assert.DoesNotContain("db timeout", entry.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Cancellation_Propagates()
    {
        _ = this._events.RedactProcessedInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException());

        _ = await Assert.ThrowsAsync<OperationCanceledException>(() => this.Redactor().RedactIfDueAsync(this._organizationA, CancellationToken.None)).ConfigureAwait(true);
    }

    [Fact]
    public async Task Worker_Sweep_CallsTheRedactorForEveryOrganization()
    {
        IChannelRegistryStore registry = Substitute.For<IChannelRegistryStore>();
        _ = registry.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<OrganizationId>>([this._organizationA, this._organizationB]));
        _ = this._events.ClaimInboundEventsAsync(Arg.Any<OrganizationId>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<Nx.Domain.Omnichannel.InboundEventRecord>>([]));
        using OmnichannelInboundWorker worker = new(
            registry,
            this._events,
            Substitute.For<IInboundMessageStore>(),
            Substitute.For<IMediaObjectStore>(),
            Substitute.For<IConversationStore>(),
            Substitute.For<IMessageStore>(),
            Substitute.For<IPostgresNotificationListener>(),
            Substitute.For<IConversationRealtimeNotifier>(),
            Substitute.For<IContactRealtimeNotifier>(), Substitute.For<IDealRealtimeNotifier>(),
            this._time,
            TimeSpan.FromMinutes(30),
            this._logger, Substitute.For<IRoutingService>(), Substitute.For<IInboxQueryStore>());

        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await this._events.Received(1).RedactProcessedInboundPayloadsAsync(this._organizationA, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this._events.Received(1).RedactProcessedInboundPayloadsAsync(this._organizationB, Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task InMemoryStore_WithFakeClock_RedactsOnlyOldProcessedPayloads()
    {
        DateTimeOffset t0 = new(2026, 12, 18, 0, 0, 0, TimeSpan.Zero);
        FakeTimeProvider clock = new(t0);
        InMemoryOmnichannelStore store = new(clock);
        Guid account = Guid.CreateVersion7();
        _ = await store.TryEnqueueInboundEventAsync(this._organizationA, account, Key, "{\"Psid\":\"" + Psid + "\"}").ConfigureAwait(true);
        _ = await store.TryEnqueueInboundEventAsync(this._organizationA, account, "unprocessed", "{\"Psid\":\"" + Psid + "\"}").ConfigureAwait(true);
        Nx.Domain.Omnichannel.InboundEventRecord claimed = (await store.ClaimInboundEventsAsync(this._organizationA, 1).ConfigureAwait(true)).Single();
        await store.MarkInboundEventProcessedAsync(this._organizationA, claimed.Id).ConfigureAwait(true);

        int none = await store.RedactProcessedInboundPayloadsAsync(this._organizationA, t0, 10).ConfigureAwait(true);
        int one = await store.RedactProcessedInboundPayloadsAsync(this._organizationA, t0.AddHours(1), 10).ConfigureAwait(true);
        int again = await store.RedactProcessedInboundPayloadsAsync(this._organizationA, t0.AddHours(1), 10).ConfigureAwait(true);
        int other = await store.RedactProcessedInboundPayloadsAsync(this._organizationB, t0.AddHours(1), 10).ConfigureAwait(true);

        Assert.Equal((0, 1, 0, 0), (none, one, again, other));
        Assert.Equal("{}", store.PeekInboundPayload(this._organizationA, claimed.ProviderEventKey));
        Assert.Contains(Psid, store.PeekInboundPayload(this._organizationA, claimed.ProviderEventKey == Key ? "unprocessed" : Key)!, StringComparison.Ordinal);
        _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.RedactProcessedInboundPayloadsAsync(this._organizationA, t0, 0)).ConfigureAwait(true);
    }

    private InboundPayloadRedactor Redactor() => new(this._events, this._time, this._logger);
}
