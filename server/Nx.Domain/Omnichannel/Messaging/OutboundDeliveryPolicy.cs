// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Buffers.Binary;

namespace Nx.Domain.Omnichannel.Messaging;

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

    /// <summary>
    /// How long after a reply was written a provider's throttle may still postpone it. A messaging window is at most a day from
    /// the customer's last message, so a day after the agent wrote the reply that window is certainly closed; the provider's
    /// rolling rate limits run over the same day.
    /// </summary>
    public static readonly TimeSpan ThrottleLimit = TimeSpan.FromHours(24);

    /// <summary>The longest one throttle pauses an account, whatever the provider states; after it one job finds out again.</summary>
    public static readonly TimeSpan MaxThrottlePause = TimeSpan.FromHours(1);

    /// <summary>
    /// The end of an account's pause after a throttle: the provider's time when it lies ahead, otherwise the back-off of the
    /// consecutive refusals; never further off than <see cref="MaxThrottlePause"/>.
    /// </summary>
    /// <param name="now">Current UTC time.</param>
    /// <param name="stated">When the provider says it accepts calls again, if it said so.</param>
    /// <param name="refusals">Refusals of the account in a row, this one included.</param>
    public static DateTimeOffset PauseUntil(DateTimeOffset now, DateTimeOffset? stated, int refusals)
    {
        DateTimeOffset until = stated is { } time && time > now ? time : now + RetryDelay(refusals);
        return until - now > MaxThrottlePause ? now + MaxThrottlePause : until;
    }

    /// <summary>
    /// Whether an attempt at <paramref name="retryAt"/> would come later than <see cref="ThrottleLimit"/> after the message was
    /// written. The writing time is the one in the version 7 message id; an id of another kind carries none and is past the limit.
    /// </summary>
    /// <param name="messageId">The message of the job.</param>
    /// <param name="retryAt">Time of the next attempt.</param>
    public static bool OutlivesThrottleLimit(Guid messageId, DateTimeOffset retryAt)
    {
        if (messageId.Version != 7)
        {
            return true;
        }

        Span<byte> bytes = stackalloc byte[16];
        _ = messageId.TryWriteBytes(bytes, bigEndian: true, out _);
        long writtenAt = (long)(BinaryPrimitives.ReadUInt64BigEndian(bytes) >> 16);
        return retryAt.ToUnixTimeMilliseconds() - writtenAt >= (long)ThrottleLimit.TotalMilliseconds;
    }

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
