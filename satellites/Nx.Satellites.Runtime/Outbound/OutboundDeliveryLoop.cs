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
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.Runtime.Ports;
using Nx.Satellites.Runtime.Internal;

namespace Nx.Satellites.Runtime.Outbound;

/// <summary>
/// Claim, lease and release mechanics of the outbound queue, shared by every connector. It never inspects provider data,
/// account state, channel kind or job kind: that is the <see cref="IMessageSender"/> adapter's business.
/// </summary>
public sealed class OutboundDeliveryLoop
{
    private readonly IOutboundJobStore _jobs;
    private readonly IMessageSender _sender;
    private readonly OutboundJobLedger _ledger;
    private readonly ILogger _logger;
    private readonly Func<Guid, bool>? _mayDeliver;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _accountGates = new();

    /// <summary>Creates the loop.</summary>
    /// <param name="jobs">The outbound queue.</param>
    /// <param name="sender">The provider adapter.</param>
    /// <param name="ledger">Records outcomes and throttles.</param>
    /// <param name="logger">Log.</param>
    /// <param name="mayDeliver">
    /// Asked before a claim and before each job of a batch: while it answers <see langword="false"/> for an account,
    /// its jobs stay pending. <see langword="null"/> always delivers.
    /// </param>
    public OutboundDeliveryLoop(IOutboundJobStore jobs, IMessageSender sender, OutboundJobLedger ledger, ILogger logger, Func<Guid, bool>? mayDeliver = null)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(logger);
        _jobs = jobs;
        _sender = sender;
        _ledger = ledger;
        _logger = logger;
        _mayDeliver = mayDeliver;
    }

    /// <summary>Waits until a pass of the account that is running now has ended.</summary>
    public async Task WaitForPassAsync(Guid channelAccountId, CancellationToken ct)
    {
        SemaphoreSlim gate = _accountGates.GetOrAdd(channelAccountId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        _ = gate.Release();
    }

    /// <summary>
    /// Claims and delivers due jobs of one account. While the provider refuses the account (<see cref="OutboundJobLedger.RefuseUntilAsync"/>)
    /// nothing is claimed, and a refusal in the middle of a batch releases the jobs that were not started, except those past the
    /// throttle limit, which fail. Until the provider answers otherwise, a claimed job past that limit fails without a call.
    /// <paramref name="ct"/> is the stop signal: once it is set nothing is claimed
    /// or started and the unstarted jobs are released; a provider call that is running gets the drain time of
    /// <see cref="ProviderCall"/>.
    /// </summary>
    public async Task ProcessAccountAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
    {
        SemaphoreSlim gate = _accountGates.GetOrAdd(channelAccountId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            OutboundReclaimResult reclaimed = await _jobs
                .ReclaimStaleOutboundJobsAsync(organizationId, channelAccountId, OutboundDeliveryPolicy.ClaimLease, OutboundDeliveryPolicy.SendLease, OutboundDeliveryPolicy.MaxAttempts, ct)
                .ConfigureAwait(false);
            if (reclaimed.Requeued > 0 || reclaimed.Failed > 0)
            {
                _logger.OutboundJobsReclaimed(channelAccountId, reclaimed.Requeued, reclaimed.Failed);
            }

            ct.ThrowIfCancellationRequested();
            if (_ledger.IsPaused(channelAccountId) || _mayDeliver?.Invoke(channelAccountId) == false)
            {
                return;
            }

            IReadOnlyList<OutboundJobRecord> jobs = await _jobs
                .ClaimOutboundJobsAsync(organizationId, channelAccountId, OutboundDeliveryPolicy.ClaimLimit, ct)
                .ConfigureAwait(false);
            if (jobs.Count == 0)
            {
                return;
            }

            List<OutboundJobRecord> unfinished = [.. jobs];
            try
            {
                await this.FailPastLimitAsync(organizationId, channelAccountId, unfinished, ct).ConfigureAwait(false);
                if (unfinished.Count == 0)
                {
                    return;
                }

                IMessageSendBatch batch = await _sender.BeginBatchAsync(organizationId, channelAccountId, ct).ConfigureAwait(false);
                HashSet<Guid> waiting = [];
                foreach (OutboundJobRecord job in unfinished.ToArray())
                {
                    ct.ThrowIfCancellationRequested();
                    if (_mayDeliver?.Invoke(channelAccountId) == false)
                    {
                        // The rest was not started and is released below.
                        break;
                    }

                    if (job.Kind == OutboundJobKind.Send && waiting.Contains(job.ConversationId))
                    {
                        // Not to overtake an earlier message: it stays unfinished and is released, its attempt refunded.
                        continue;
                    }

                    await this.DeliverGuardedAsync(organizationId, batch, job, ct).ConfigureAwait(false);
                    _ = unfinished.Remove(job);
                    if (_ledger.TakeUnsettled(job.Id))
                    {
                        _ = waiting.Add(job.ConversationId);
                    }

                    if (_ledger.IsPaused(channelAccountId))
                    {
                        // What is left was not started. The rest of it is released below.
                        await this.FailPastLimitAsync(organizationId, channelAccountId, unfinished, ct).ConfigureAwait(false);
                        break;
                    }
                }
            }
            finally
            {
                if (unfinished.Count > 0)
                {
                    await this.ReleaseUnfinishedAsync(organizationId, channelAccountId, unfinished, ct).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <summary>
    /// Fails the stale claimed jobs and every due pending job of an account that is logged out. Never reads a token and never
    /// calls the provider. Only for accounts that are not active.
    /// </summary>
    public async Task FailPendingAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
    {
        SemaphoreSlim gate = _accountGates.GetOrAdd(channelAccountId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // A connector killed during a send leaves claims that no delivery pass of this account will ever take back.
            int stale = await _jobs
                .FailStaleOutboundJobsAsync(organizationId, channelAccountId, OutboundDeliveryPolicy.ClaimLease, OutboundDeliveryPolicy.SendLease, OutboundFailureCodes.AccountNotActive, ct)
                .ConfigureAwait(false);
            if (stale > 0)
            {
                _logger.OutboundJobsReclaimed(channelAccountId, 0, stale);
            }

            IReadOnlyList<OutboundJobRecord> jobs = await _jobs
                .ClaimOutboundJobsAsync(organizationId, channelAccountId, OutboundDeliveryPolicy.ClaimLimit, ct)
                .ConfigureAwait(false);
            if (jobs.Count == 0)
            {
                return;
            }

            await _jobs
                .FailOutboundJobsAsync(organizationId, [.. jobs.Select(static j => j.Id)], OutboundFailureCodes.AccountNotActive, ct)
                .ConfigureAwait(false);
            _logger.PendingJobsFailed(channelAccountId, jobs.Count);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    private async Task FailPastLimitAsync(OrganizationId organizationId, Guid channelAccountId, List<OutboundJobRecord> unstarted, CancellationToken ct)
    {
        IReadOnlyCollection<Guid> failed = await _ledger.FailPastLimitAsync(organizationId, channelAccountId, unstarted, ct).ConfigureAwait(false);
        _ = unstarted.RemoveAll(j => failed.Contains(j.Id));
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier: the release must never mask the original outcome.")]
    private async Task ReleaseUnfinishedAsync(OrganizationId organizationId, Guid channelAccountId, List<OutboundJobRecord> unfinished, CancellationToken stop)
    {
        try
        {
            Guid[] ids = [.. unfinished.Select(static j => j.Id)];
            await _ledger.RecordAsync(write => _jobs.ReleaseUnstartedOutboundJobsAsync(organizationId, ids, write), stop).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.OutboundReleaseFailed(channelAccountId, ex.GetType().Name);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Per-job fault barrier: one faulting job must not strand the rest of the batch.")]
    private async Task DeliverGuardedAsync(OrganizationId organizationId, IMessageSendBatch batch, OutboundJobRecord job, CancellationToken ct)
    {
        OutboundAttempt attempt = new(job);
        try
        {
            await batch.DeliverAsync(job, attempt, ct).ConfigureAwait(false);
        }
        catch (ProviderCallNotStartedException) when (attempt.SendStarted)
        {
            // The stop arrived between the send fence and the call. Nothing left this process, so the retry is safe.
            await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.ConnectorStopping, true, ct).ConfigureAwait(false);
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.JobFaulted(job.Id, ex.GetType().Name);
            try
            {
                // After the provider call started the outcome is unknown: never retried automatically (at-most-once).
                string reason = attempt.SendStarted ? OutboundFailureCodes.SendOutcomeUnknown : OutboundFailureCodes.InternalError;
                await _ledger.FailAsync(organizationId, job, reason, !attempt.SendStarted, ct).ConfigureAwait(false);
            }
            catch (Exception failure)
            {
                // The job stays claimed, so it is still ahead of the later messages.
                _ledger.MarkUnsettled(job);
                _logger.FailRecordingFailed(job.Id, failure.GetType().Name);
            }
        }
    }
}
