// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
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
    public async Task FailAsync(OrganizationId organizationId, OutboundJobRecord job, string reason, bool retryable, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(job);
        DateTimeOffset? retryAt = OutboundDeliveryPolicy.NextAttemptAt(_time.GetUtcNow(), job.Attempts, retryable);

        await _jobs.FailOutboundJobAsync(organizationId, job.Id, reason, retryAt, ct).ConfigureAwait(false);
        _logger.Finished(job.Id, retryAt is null ? "failed:" + reason : "retry:" + reason);
    }

    /// <summary>Completes a job with the provider message id.</summary>
    public async Task CompleteAsync(OrganizationId organizationId, OutboundJobRecord job, string providerMessageId, string clientMessageId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(job);
        await _jobs.CompleteOutboundJobAsync(organizationId, job.Id, providerMessageId, clientMessageId, ct).ConfigureAwait(false);
        _logger.Finished(job.Id, "sent");
    }

    /// <summary>Takes the send fence. Returns <see langword="false"/> when the claim was lost and nothing may be sent.</summary>
    public async Task<bool> TryStartSendAsync(OrganizationId organizationId, OutboundAttempt attempt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (!await _jobs.MarkOutboundSendStartedAsync(organizationId, attempt.Job.Id, ct).ConfigureAwait(false))
        {
            _logger.ClaimLost(attempt.Job.Id);
            return false;
        }

        attempt.SendStarted = true;
        return true;
    }
}
