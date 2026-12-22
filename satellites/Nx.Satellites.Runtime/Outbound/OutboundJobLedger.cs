// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.Runtime.Hosting;
using Nx.Satellites.Runtime.Internal;

namespace Nx.Satellites.Runtime.Outbound;

/// <summary>Records outbound job outcomes (fail, complete, send fence). One reason to change: how outcomes are recorded.</summary>
public sealed class OutboundJobLedger
{
    private readonly IOutboundJobStore _jobs;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Creates the ledger.</summary>
    public OutboundJobLedger(IOutboundJobStore jobs, TimeProvider time, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _jobs = jobs;
        _time = time;
        _logger = logger;
    }

    /// <summary>Fails a job permanently or schedules a retry per the delivery policy.</summary>
    public async Task FailAsync(OrganizationId organizationId, OutboundJobRecord job, string reason, bool retryable, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(job);
        DateTimeOffset? retryAt = OutboundDeliveryPolicy.NextAttemptAt(_time.GetUtcNow(), job.Attempts, retryable);

        await this.RecordAsync(ct => _jobs.FailOutboundJobAsync(organizationId, job.Id, reason, retryAt, ct), stop).ConfigureAwait(false);
        _logger.Finished(job.Id, retryAt is null ? "failed:" + reason : "retry:" + reason);
    }

    /// <summary>Completes a job with the provider message id.</summary>
    public async Task CompleteAsync(OrganizationId organizationId, OutboundJobRecord job, string providerMessageId, string clientMessageId, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(job);
        await this.RecordAsync(ct => _jobs.CompleteOutboundJobAsync(organizationId, job.Id, providerMessageId, clientMessageId, ct), stop).ConfigureAwait(false);
        _logger.Finished(job.Id, "sent");
    }

    /// <summary>
    /// Writes what is already known. The stop signal does not cancel the write, so a stop cannot lose an outcome; once
    /// <paramref name="stop"/> is set the write has <see cref="ShutdownTiming.WriteLimit"/> left. Without a stop only the
    /// store's own command timeout bounds it. A write lost during a stop is logged by its exception type.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Logs the type of a write lost during a stop and rethrows.")]
    public async Task RecordAsync(Func<CancellationToken, Task> write, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(write);
        using CancellationTokenSource limit = new(Timeout.InfiniteTimeSpan, _time);
        using CancellationTokenRegistration onStop = stop.Register(
            static state => ((CancellationTokenSource)state!).CancelAfter(ShutdownTiming.WriteLimit), limit);
        try
        {
            await write(limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (stop.IsCancellationRequested)
        {
            _logger.WriteLostDuringStop(ex.GetType().Name);
            throw;
        }
    }

    /// <summary>Takes the send fence. Returns <see langword="false"/> when the claim was lost and nothing may be sent.</summary>
    public async Task<bool> TryStartSendAsync(OrganizationId organizationId, OutboundAttempt attempt, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        stop.ThrowIfCancellationRequested();

        // Not cancelled by the stop: a fence write cut half-way would leave it unknown whether the job may be released.
        bool fenced = false;
        await this.RecordAsync(async ct => fenced = await _jobs.MarkOutboundSendStartedAsync(organizationId, attempt.Job.Id, ct).ConfigureAwait(false), stop)
            .ConfigureAwait(false);
        if (!fenced)
        {
            _logger.ClaimLost(attempt.Job.Id);
            return false;
        }

        attempt.SendStarted = true;
        return true;
    }
}
