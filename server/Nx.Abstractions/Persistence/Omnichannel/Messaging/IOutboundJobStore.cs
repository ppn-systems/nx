// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Abstractions.Persistence.Omnichannel.Messaging;

/// <summary>Which claimed jobs of an account count as abandoned, and what becomes of them.</summary>
/// <param name="ClaimLease">Age at which a claim whose send never started is stale.</param>
/// <param name="SendLease">Age at which a started send is stale.</param>
/// <param name="MaxAttempts">Attempts a job may use before a stale claim fails it instead of requeueing it.</param>
public sealed record OutboundTakeBack(TimeSpan ClaimLease, TimeSpan SendLease, int MaxAttempts)
{
    /// <summary>
    /// Set for an account that is not active: every stale claim is failed and none is requeued, a job whose send never started
    /// with this reason.
    /// </summary>
    public string? InactiveReason { get; init; }

    /// <summary>Told how many jobs were taken back, after the transaction committed.</summary>
    public Action<OutboundReclaimResult>? TakenBack { get; init; }
}

/// <summary>
/// Persistence port for the outbound delivery job queue of the connectors.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IOutboundJobStore
{
    /// <summary>
    /// Takes back the stale claimed jobs of one channel account and then claims its due jobs, in one transaction and one round
    /// trip when nothing has to be settled, and returns the claimed jobs in the order to send them.
    /// <para>
    /// Taking back: never-started claims and idempotent reaction jobs are requeued up to <see cref="OutboundTakeBack.MaxAttempts"/>;
    /// a user-visible send that had started is failed as <c>send_outcome_unknown</c> (at-most-once across a crash) and the
    /// messages of failed send jobs are marked failed. With <see cref="OutboundTakeBack.InactiveReason"/> nothing is requeued.
    /// </para>
    /// <para>
    /// Claiming: the send jobs of one conversation come in the order their messages were written; on an active account a job
    /// waits while an earlier one of its conversation is claimed, waits for a retry, or is a text part behind its unsent
    /// attachment. Reactions neither wait nor hold. A <paramref name="limit"/> of 0 claims nothing.
    /// </para>
    /// </summary>
    Task<IReadOnlyList<OutboundJobRecord>> ClaimOutboundJobsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        OutboundTakeBack takeBack,
        int limit,
        CancellationToken ct = default);

    /// <summary>Gets the provider thread, body, and attachment reference needed to deliver one job, or <see langword="null"/>.</summary>
    Task<OutboundDispatch?> GetOutboundDispatchAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default);

    /// <summary>Gets the quote data of a send job (connector only), or <see langword="null"/> when the job quotes nothing usable.</summary>
    Task<QuoteDispatch?> GetQuoteDispatchAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default);

    /// <summary>Gets the mentions stored with the message of a send job, in ordinal order; empty when it has none (connector only).</summary>
    Task<IReadOnlyList<ChannelMention>> GetOutboundMentionsAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct);

    /// <summary>Marks a job and its message as sent.</summary>
    Task CompleteOutboundJobAsync(
        OrganizationId organizationId,
        Guid jobId,
        string providerMessageId,
        string providerCliMessageId = "",
        CancellationToken ct = default);

    /// <summary>Fails a job permanently (<paramref name="retryAt"/> null) or schedules a retry.</summary>
    Task FailOutboundJobAsync(OrganizationId organizationId, Guid jobId, string errorMessage, DateTimeOffset? retryAt, CancellationToken ct = default);

    /// <summary>
    /// Returns a claimed job to pending until <paramref name="retryAt"/> and refunds its attempt, for a send the provider refused
    /// without delivering: the refusal does not count against the job. A job that is no longer claimed is left untouched.
    /// </summary>
    Task DeferOutboundJobAsync(OrganizationId organizationId, Guid jobId, string errorMessage, DateTimeOffset retryAt, CancellationToken ct = default);

    /// <summary>
    /// Permanently fails every listed job that is still claimed (<c>Sending</c>) in one transaction; a job in any other state is
    /// left untouched. The message of a failed send job is marked failed and the dependent text part of a failed attachment part
    /// is failed, exactly as <see cref="FailOutboundJobAsync"/> does with a null retry time. Empty <paramref name="jobIds"/> is a no-op.
    /// </summary>
    Task FailOutboundJobsAsync(OrganizationId organizationId, IReadOnlyCollection<Guid> jobIds, string errorMessage, CancellationToken ct = default);

    /// <summary>
    /// Fencing token: records that the provider call of a claimed job is about to start. Returns <see langword="true"/> only
    /// when this call moved a job that is still sending and had not started; <see langword="false"/> means the job was
    /// reclaimed, finished or started elsewhere and the caller must not send.
    /// </summary>
    Task<bool> MarkOutboundSendStartedAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default);

    /// <summary>Returns claimed jobs whose send never started to pending and refunds the attempt. Started jobs are untouched.</summary>
    Task ReleaseUnstartedOutboundJobsAsync(OrganizationId organizationId, IReadOnlyCollection<Guid> jobIds, CancellationToken ct = default);
}
