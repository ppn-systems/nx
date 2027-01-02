// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Runtime.Hosting;
using Nx.Satellites.Runtime.Internal;

namespace Nx.Satellites.Runtime.Outbound;

/// <summary>Records outbound job outcomes (fail, complete, send fence). One reason to change: how outcomes are recorded.</summary>
public sealed class OutboundJobLedger
{
    private readonly IOutboundJobStore _jobs;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    // Send jobs that did not settle for good: scheduled for a retry, or no longer held by this claim.
    private readonly ConcurrentDictionary<Guid, bool> _unsettled = new();

    // Accounts in a refusal streak: refused, and no definite other answer since. Held in memory only: after a restart the first
    // refusal sets it again.
    private readonly ConcurrentDictionary<Guid, Pause> _pauses = new();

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

        if (retryAt is not null)
        {
            this.MarkUnsettled(job);
        }

        await this.RecordAsync(ct => _jobs.FailOutboundJobAsync(organizationId, job.Id, reason, retryAt, ct), stop).ConfigureAwait(false);
        _logger.Finished(job.Id, retryAt is null ? "failed:" + reason : "retry:" + reason);
    }

    /// <summary>
    /// Records that the provider refused a send job without delivering it and takes no call of this account for a while. The
    /// account is paused until <paramref name="retryAt"/>, or by the delivery policy when the provider named no time. The job
    /// waits for the end of the pause without using an attempt, or fails with <paramref name="reason"/> when that end lies past
    /// <see cref="OutboundDeliveryPolicy.ThrottleLimit"/>. The delivery loop holds the account's other send jobs to the same
    /// limit until <see cref="EndRefusalStreak"/> or a completed job ends the streak.
    /// </summary>
    public async Task RefuseUntilAsync(OrganizationId organizationId, OutboundJobRecord job, string reason, DateTimeOffset? retryAt, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(job);
        DateTimeOffset now = _time.GetUtcNow();
        int refusals = _pauses.TryGetValue(job.ChannelAccountId, out Pause? pause) ? pause.Refusals + 1 : 1;
        DateTimeOffset until = OutboundDeliveryPolicy.PauseUntil(now, retryAt, refusals);

        // Set before the write: the account waits even when the outcome cannot be recorded.
        _pauses[job.ChannelAccountId] = new Pause(until, refusals, reason);

        if (OutboundDeliveryPolicy.OutlivesThrottleLimit(job.MessageId, until))
        {
            await this.RecordAsync(ct => _jobs.FailOutboundJobAsync(organizationId, job.Id, reason, null, ct), stop).ConfigureAwait(false);
            _logger.Finished(job.Id, "failed:" + reason);
            return;
        }

        this.MarkUnsettled(job);
        await this.RecordAsync(ct => _jobs.DeferOutboundJobAsync(organizationId, job.Id, reason, until, ct), stop).ConfigureAwait(false);
        _logger.Finished(job.Id, "retry:" + reason);
    }

    /// <summary>Records that the deadline of a provider call ran out before its answer.</summary>
    public static void ReportSendTimedOut(ILogger logger, Guid jobId) => logger.OutboundSendTimedOut(jobId);

    /// <summary>
    /// Records that the provider gave the account a definite answer other than a refusal, so the next refusal is the first of a
    /// new streak. An unknown outcome is not such an answer.
    /// </summary>
    public void EndRefusalStreak(Guid channelAccountId) => _ = _pauses.TryRemove(channelAccountId, out _);

    /// <summary>Whether the provider refused the account and the time to try again has not come.</summary>
    internal bool IsPaused(Guid channelAccountId)
        => _pauses.TryGetValue(channelAccountId, out Pause? pause) && _time.GetUtcNow() < pause.Until;

    /// <summary>
    /// For an account in a refusal streak, fails the unstarted send jobs that cannot be tried within
    /// <see cref="OutboundDeliveryPolicy.ThrottleLimit"/>: at the end of the running pause, or now when it is over. Returns
    /// their ids; none for an account without a refusal.
    /// </summary>
    internal async Task<IReadOnlyCollection<Guid>> FailPastLimitAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        IReadOnlyList<OutboundJobRecord> unstarted,
        CancellationToken stop)
    {
        if (!_pauses.TryGetValue(channelAccountId, out Pause? pause))
        {
            return [];
        }

        DateTimeOffset now = _time.GetUtcNow();
        DateTimeOffset nextTry = pause.Until > now ? pause.Until : now;

        // A reaction's message id is that of the message it reacts to, so its age says nothing about the job.
        HashSet<Guid> past = [.. unstarted
            .Where(j => j.Kind == OutboundJobKind.Send && OutboundDeliveryPolicy.OutlivesThrottleLimit(j.MessageId, nextTry))
            .Select(static j => j.Id)];
        if (past.Count == 0)
        {
            return past;
        }

        await this.RecordAsync(ct => _jobs.FailOutboundJobsAsync(organizationId, past, pause.Reason, ct), stop).ConfigureAwait(false);
        foreach (Guid jobId in past)
        {
            _logger.Finished(jobId, "failed:" + pause.Reason);
        }

        return past;
    }

    /// <summary>
    /// Whether the later messages of the job's conversation must wait, because this send job was not settled for good. Asking
    /// forgets the job.
    /// </summary>
    internal bool TakeUnsettled(Guid jobId) => _unsettled.TryRemove(jobId, out _);

    // A reaction holds nothing up.
    internal void MarkUnsettled(OutboundJobRecord job)
    {
        if (job.Kind == OutboundJobKind.Send)
        {
            _unsettled[job.Id] = true;
        }
    }

    /// <summary>Completes a job with the provider message id.</summary>
    public async Task CompleteAsync(OrganizationId organizationId, OutboundJobRecord job, string providerMessageId, string clientMessageId, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(job);
        // The provider takes calls again, so the next refusal starts from the shortest pause.
        this.EndRefusalStreak(job.ChannelAccountId);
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
        try
        {
            await StopBoundedWrite.RunAsync(write, _time, stop).ConfigureAwait(false);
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
            this.MarkUnsettled(attempt.Job);
            _logger.ClaimLost(attempt.Job.Id);
            return false;
        }

        attempt.SendStarted = true;
        return true;
    }

    // The end of the pause, the refusals in a row and the reason a job fails with when it cannot wait.
    private sealed record Pause(DateTimeOffset Until, int Refusals, string Reason);
}
