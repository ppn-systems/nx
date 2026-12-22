// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.Runtime.Outbound;
using Nx.Satellites.Runtime.Ports;
using Xunit;

namespace Nx.Satellites.TestDoubles;

/// <summary>What the contract suite needs from a provider adapter under test.</summary>
public interface IOutboundAdapterHarness : IDisposable
{
    /// <summary>The adapter under test.</summary>
    IMessageSender Sender { get; }

    /// <summary>The channel kind the adapter must report.</summary>
    ChannelKind DeclaredKind { get; }

    /// <summary>Marker text carried by the seeded job body; it must never reach a log line.</summary>
    string JobBodyMarker { get; }

    /// <summary>Number of provider calls made so far.</summary>
    int ProviderCallCount { get; }

    /// <summary>False when the provider has no failure that is retryable before the send fence.</summary>
    bool HasRetryableFailureBeforeSend { get; }

    /// <summary>The provider accepts the next call and returns the message id.</summary>
    void ProviderSucceeds(string providerMessageId);

    /// <summary>The provider rejects the next call permanently.</summary>
    void ProviderRejectsPermanently();

    /// <summary>The next job fails with a retryable fault before anything is sent.</summary>
    void ProviderFailsRetryablyBeforeSend();

    /// <summary>The next provider call has an unknown outcome (transport fault, 5xx, deadline).</summary>
    void ProviderOutcomeIsAmbiguous();

    /// <summary>Seeds an active account and one claimable job.</summary>
    Task SeedActiveAccountAndJobAsync();

    /// <summary>Seeds an account that is not active and one claimable job.</summary>
    Task SeedInactiveAccountAndJobAsync();
}

/// <summary>The Liskov suite every outbound adapter must pass, driven through the real <see cref="OutboundDeliveryLoop"/>.</summary>
public abstract class OutboundDeliveryContractTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    private readonly List<IOutboundAdapterHarness> _harnesses = [];

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Creates the adapter harness over the recording store.</summary>
    protected abstract IOutboundAdapterHarness CreateHarness(IOutboundJobStore jobs, TimeProvider time, ILogger logger);

    /// <summary>Disposes every harness created by the facts.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
        {
            return;
        }

        foreach (IOutboundAdapterHarness harness in _harnesses)
        {
            harness.Dispose();
        }
    }

    [Fact]
    public async Task Success_CompletesTheJobOnceWithTheProviderMessageId()
    {
        Rig rig = await this.ArrangeAsync(active: true).ConfigureAwait(true);
        rig.Harness.ProviderSucceeds("provider-msg-1");

        await rig.Loop.ProcessAccountAsync(rig.Store.Organization, rig.Store.AccountId, default).ConfigureAwait(true);

        (Guid jobId, string providerMessageId) = Assert.Single(rig.Store.Completed);
        Assert.Equal(rig.Store.Jobs[0].Id, jobId);
        Assert.Equal("provider-msg-1", providerMessageId);
        Assert.Empty(rig.Store.Failed);
    }

    [Fact]
    public async Task PermanentRejection_FailsWithoutRetryAt()
    {
        Rig rig = await this.ArrangeAsync(active: true).ConfigureAwait(true);
        rig.Harness.ProviderRejectsPermanently();

        await rig.Loop.ProcessAccountAsync(rig.Store.Organization, rig.Store.AccountId, default).ConfigureAwait(true);

        FailedJob failed = Assert.Single(rig.Store.Failed);
        Assert.Null(failed.RetryAt);
        Assert.Empty(rig.Store.Completed);
    }

    [Fact]
    public async Task AmbiguousOutcomeAfterSendStarted_FailsWithoutRetryAt()
    {
        Rig rig = await this.ArrangeAsync(active: true).ConfigureAwait(true);
        rig.Harness.ProviderOutcomeIsAmbiguous();

        await rig.Loop.ProcessAccountAsync(rig.Store.Organization, rig.Store.AccountId, default).ConfigureAwait(true);

        FailedJob failed = Assert.Single(rig.Store.Failed);
        Assert.Null(failed.RetryAt);
        Assert.Empty(rig.Store.Completed);
    }

    [Fact]
    public async Task RetryableFailureBeforeSend_SchedulesARetry()
    {
        Rig rig = await this.ArrangeAsync(active: true).ConfigureAwait(true);
        if (!rig.Harness.HasRetryableFailureBeforeSend)
        {
            // Documented N/A: this provider has no failure that can be retried before the send fence is taken.
            return;
        }

        rig.Harness.ProviderFailsRetryablyBeforeSend();

        await rig.Loop.ProcessAccountAsync(rig.Store.Organization, rig.Store.AccountId, default).ConfigureAwait(true);

        FailedJob failed = Assert.Single(rig.Store.Failed);
        _ = Assert.NotNull(failed.RetryAt);
        Assert.Equal(0, rig.Harness.ProviderCallCount);
    }

    [Fact]
    public async Task LostSendFence_DoesNotCallTheProviderAndDoesNotFailTheJob()
    {
        Rig rig = await this.ArrangeAsync(active: true).ConfigureAwait(true);
        rig.Harness.ProviderSucceeds("provider-msg-1");
        rig.Store.FenceResult = false;

        await rig.Loop.ProcessAccountAsync(rig.Store.Organization, rig.Store.AccountId, default).ConfigureAwait(true);

        Assert.Equal(0, rig.Harness.ProviderCallCount);
        Assert.Empty(rig.Store.Failed);
        Assert.Empty(rig.Store.Completed);
    }

    [Fact]
    public async Task InactiveAccount_FailsAccountNotActive_AndDoesNotCallTheProvider()
    {
        Rig rig = await this.ArrangeAsync(active: false).ConfigureAwait(true);

        await rig.Loop.ProcessAccountAsync(rig.Store.Organization, rig.Store.AccountId, default).ConfigureAwait(true);

        FailedJob failed = Assert.Single(rig.Store.Failed);
        Assert.Equal("account_not_active", failed.Reason);
        Assert.Null(failed.RetryAt);
        Assert.Equal(0, rig.Harness.ProviderCallCount);
    }

    [Fact]
    public async Task NoJobText_AppearsInLogs()
    {
        Rig rig = await this.ArrangeAsync(active: true).ConfigureAwait(true);
        rig.Harness.ProviderRejectsPermanently();

        await rig.Loop.ProcessAccountAsync(rig.Store.Organization, rig.Store.AccountId, default).ConfigureAwait(true);

        Assert.NotEmpty(rig.Logger.Lines);
        Assert.DoesNotContain(rig.Logger.Lines, line => line.Contains(rig.Harness.JobBodyMarker, StringComparison.Ordinal));
    }

    [Fact]
    public async Task FailPending_FailsAllInOneBatchedCallWithoutTouchingTheProvider()
    {
        Rig rig = await this.ArrangeAsync(active: false).ConfigureAwait(true);

        await rig.Loop.FailPendingAsync(rig.Store.Organization, rig.Store.AccountId, default).ConfigureAwait(true);

        (IReadOnlyCollection<Guid> ids, string reason) = Assert.Single(rig.Store.FailedBatches);
        Assert.Equal(rig.Store.Jobs.Select(static j => j.Id).Order(), ids.Order());
        Assert.Equal("account_not_active", reason);
        Assert.Empty(rig.Store.Failed);
        Assert.Equal(0, rig.Harness.ProviderCallCount);
    }

    [Fact]
    public async Task Kind_IsStable()
    {
        Rig rig = await this.ArrangeAsync(active: true).ConfigureAwait(true);

        Assert.Equal(rig.Harness.DeclaredKind, rig.Harness.Sender.Kind);
        Assert.NotEqual(default, rig.Harness.Sender.Kind);
        Assert.Equal(rig.Harness.Sender.Kind, rig.Harness.Sender.Kind);
    }

    private async Task<Rig> ArrangeAsync(bool active)
    {
        RecordingOutboundJobStore store = new();
        CapturingLogger logger = new();
        FakeTimeProvider time = new(s_now);
        IOutboundAdapterHarness harness = this.CreateHarness(store, time, logger);
        _harnesses.Add(harness);
        await (active ? harness.SeedActiveAccountAndJobAsync() : harness.SeedInactiveAccountAndJobAsync()).ConfigureAwait(true);
        OutboundDeliveryLoop loop = new(store, harness.Sender, new OutboundJobLedger(store, time, logger), logger);
        return new Rig(store, harness, loop, logger);
    }

    private sealed record Rig(RecordingOutboundJobStore Store, IOutboundAdapterHarness Harness, OutboundDeliveryLoop Loop, CapturingLogger Logger);
}

/// <summary>One failed job as recorded by <see cref="RecordingOutboundJobStore"/>.</summary>
public sealed record FailedJob(Guid JobId, string Reason, DateTimeOffset? RetryAt);

/// <summary>Substitute-free recording fake of the outbound job queue. Adapters seed jobs and dispatches through it.</summary>
public sealed class RecordingOutboundJobStore : IOutboundJobStore
{
    private readonly List<OutboundJobRecord> _jobs = [];
    private readonly Dictionary<Guid, OutboundDispatch> _dispatches = [];
    private bool _claimed;

    /// <summary>Organization the fake serves.</summary>
    public OrganizationId Organization { get; } = OrganizationId.NewVersion7();

    /// <summary>Channel account the fake serves.</summary>
    public Guid AccountId { get; } = Guid.CreateVersion7();

    /// <summary>The seeded jobs.</summary>
    public List<OutboundJobRecord> Jobs => _jobs;

    /// <summary>Result of the send fence.</summary>
    public bool FenceResult { get; set; } = true;

    /// <summary>Jobs completed with their provider message id.</summary>
    public List<(Guid JobId, string ProviderMessageId)> Completed { get; } = [];

    /// <summary>Single-job failures.</summary>
    public List<FailedJob> Failed { get; } = [];

    /// <summary>Batched failures.</summary>
    public List<(IReadOnlyCollection<Guid> JobIds, string Reason)> FailedBatches { get; } = [];

    /// <summary>Releases of unstarted jobs.</summary>
    public List<IReadOnlyCollection<Guid>> Released { get; } = [];

    /// <summary>Mentions stored per job id; a job without an entry has none.</summary>
    public Dictionary<Guid, IReadOnlyList<ChannelMention>> Mentions { get; } = [];

    /// <summary>Seeds a claimable job and its dispatch.</summary>
    public void Seed(OutboundJobRecord job, OutboundDispatch dispatch)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(dispatch);
        _jobs.Add(job);
        _dispatches[job.Id] = dispatch;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OutboundJobRecord>> ClaimOutboundJobsAsync(OrganizationId organizationId, Guid channelAccountId, int limit, CancellationToken ct = default)
    {
        if (_claimed)
        {
            return Task.FromResult<IReadOnlyList<OutboundJobRecord>>([]);
        }

        _claimed = true;
        return Task.FromResult<IReadOnlyList<OutboundJobRecord>>([.. _jobs]);
    }

    /// <inheritdoc />
    public Task<OutboundDispatch?> GetOutboundDispatchAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
        => Task.FromResult(_dispatches.GetValueOrDefault(jobId));

    /// <inheritdoc />
    public Task<QuoteDispatch?> GetQuoteDispatchAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
        => Task.FromResult<QuoteDispatch?>(null);

    /// <inheritdoc />
    public Task<IReadOnlyList<ChannelMention>> GetOutboundMentionsAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct)
        => Task.FromResult(this.Mentions.GetValueOrDefault(jobId) ?? []);

    /// <inheritdoc />
    public Task CompleteOutboundJobAsync(OrganizationId organizationId, Guid jobId, string providerMessageId, string providerCliMessageId = "", CancellationToken ct = default)
    {
        this.Completed.Add((jobId, providerMessageId));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task FailOutboundJobAsync(OrganizationId organizationId, Guid jobId, string errorMessage, DateTimeOffset? retryAt, CancellationToken ct = default)
    {
        this.Failed.Add(new FailedJob(jobId, errorMessage, retryAt));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task FailOutboundJobsAsync(OrganizationId organizationId, IReadOnlyCollection<Guid> jobIds, string errorMessage, CancellationToken ct = default)
    {
        this.FailedBatches.Add((jobIds, errorMessage));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> MarkOutboundSendStartedAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
        => Task.FromResult(this.FenceResult);

    /// <inheritdoc />
    public Task ReleaseUnstartedOutboundJobsAsync(OrganizationId organizationId, IReadOnlyCollection<Guid> jobIds, CancellationToken ct = default)
    {
        this.Released.Add(jobIds);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<OutboundReclaimResult> ReclaimStaleOutboundJobsAsync(OrganizationId organizationId, Guid channelAccountId, TimeSpan claimLease, TimeSpan sendLease, int maxAttempts, CancellationToken ct = default)
        => Task.FromResult(new OutboundReclaimResult(0, 0));
}
