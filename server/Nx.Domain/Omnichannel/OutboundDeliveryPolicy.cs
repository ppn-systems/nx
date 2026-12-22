// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel;

/// <summary>Pure rules of outbound omnichannel delivery shared by the connector senders: limits, leases, back-off and part handling.</summary>
public static class OutboundDeliveryPolicy
{
    private static readonly TimeSpan[] s_retryDelays = [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10)];

    /// <summary>Maximum jobs claimed per account per pass.</summary>
    public const int ClaimLimit = 20;

    /// <summary>Attempt ceiling after which a failed job is no longer retried.</summary>
    public const int MaxAttempts = 4;

    /// <summary>Lease after which never-started jobs of a still-held batch are requeued.</summary>
    public static readonly TimeSpan ClaimLease = TimeSpan.FromMinutes(15);

    /// <summary>Lease after which a job whose send started but never finished is reclaimed.</summary>
    public static readonly TimeSpan SendLease = TimeSpan.FromMinutes(10);

    /// <summary>Back-off before the next attempt: 30 s, then 2 min, then 10 min for the third attempt onwards.</summary>
    /// <param name="attempts">Attempts made so far.</param>
    public static TimeSpan RetryDelay(int attempts)
        => s_retryDelays[Math.Clamp(attempts - 1, 0, s_retryDelays.Length - 1)];

    /// <summary>The time of the next attempt, or <see langword="null"/> when the job is not retryable or reached <see cref="MaxAttempts"/>.</summary>
    /// <param name="now">Current UTC time.</param>
    /// <param name="attempts">Attempts made so far.</param>
    /// <param name="retryable">Whether the failure may be retried.</param>
    public static DateTimeOffset? NextAttemptAt(DateTimeOffset now, int attempts, bool retryable)
        => retryable && attempts < MaxAttempts ? now + RetryDelay(attempts) : null;

    /// <summary>
    /// Whether a job sends a file: an attachment part always, a text part never, and any other part only when its message holds one.
    /// </summary>
    /// <param name="part">The outbound part of the job.</param>
    /// <param name="attachmentObjectId">The attachment object of the message, if any.</param>
    public static bool SendsAttachment(OutboundPart part, Guid? attachmentObjectId)
        => part switch
        {
            OutboundPart.Attachment => true,
            OutboundPart.Text => false,
            OutboundPart.Whole => attachmentObjectId is not null,
            _ => attachmentObjectId is not null,
        };
}
