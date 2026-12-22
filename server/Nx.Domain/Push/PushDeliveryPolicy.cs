// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Push;

/// <summary>Result of one send to one device as the policy sees it.</summary>
public readonly record struct PushDeviceResult(PushDeviceOutcome Outcome, TimeSpan? RetryAfter);

/// <summary>The decision for a whole job: its next state, failure code and, for a retry, the delay before the next attempt.</summary>
public readonly record struct PushDeliveryVerdict(PushDeliveryState State, string FailureCode, TimeSpan? RetryDelay);

/// <summary>Pure delivery policy: aggregates per-device results into one job verdict and owns the retry budget and schedule (10 s, 1 min, 5 min, 30 min; the fifth failed attempt is final).</summary>
public static class PushDeliveryPolicy
{
    /// <summary>Maximum delivery attempts per job.</summary>
    public const int MaxAttempts = 5;

    private static readonly TimeSpan[] s_delays =
    [
        TimeSpan.FromSeconds(10),
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(30),
    ];

    /// <summary>
    /// Returns the delay before the next attempt after <paramref name="attempts"/> attempts (including the one that just
    /// failed), or <see langword="null"/> when the budget is exhausted. A provider <paramref name="retryAfter"/> may only lengthen it.
    /// </summary>
    public static TimeSpan? NextDelay(int attempts, TimeSpan? retryAfter)
    {
        if (attempts >= MaxAttempts)
        {
            return null;
        }

        TimeSpan delay = s_delays[Math.Clamp(attempts - 1, 0, s_delays.Length - 1)];
        return retryAfter is { } hinted && hinted > delay ? hinted : delay;
    }

    /// <summary>Decides the job verdict from the per-device results: any accepted wins; else any retry; else any rejection; else no usable device.</summary>
    public static PushDeliveryVerdict Decide(ReadOnlySpan<PushDeviceResult> results, int attempts)
    {
        bool accepted = false;
        bool retry = false;
        bool rejected = false;
        TimeSpan? retryAfter = null;
        foreach (PushDeviceResult result in results)
        {
            switch (result.Outcome)
            {
                case PushDeviceOutcome.Accepted:
                    accepted = true;
                    break;
                case PushDeviceOutcome.Rejected:
                    rejected = true;
                    break;
                case PushDeviceOutcome.Retry:
                    retry = true;
                    if (result.RetryAfter is { } hinted && (retryAfter is null || hinted > retryAfter))
                    {
                        retryAfter = hinted;
                    }

                    break;
                case PushDeviceOutcome.InvalidToken:
                default:
                    break;
            }
        }

        if (accepted)
        {
            return new PushDeliveryVerdict(PushDeliveryState.Sent, string.Empty, null);
        }

        if (retry)
        {
            return NextDelay(attempts, retryAfter) is { } delay
                ? new PushDeliveryVerdict(PushDeliveryState.Pending, PushDeliveryFailureCodes.Retry, delay)
                : new PushDeliveryVerdict(PushDeliveryState.Failed, PushDeliveryFailureCodes.RetriesExhausted, null);
        }

        return rejected
            ? new PushDeliveryVerdict(PushDeliveryState.Failed, PushDeliveryFailureCodes.Rejected, null)
            : new PushDeliveryVerdict(PushDeliveryState.NoDevice, PushDeliveryFailureCodes.AllTokensInvalid, null);
    }
}
