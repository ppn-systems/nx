// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Push;
using Xunit;

namespace Nx.Application.Tests.Push;

public sealed class PushDeliveryPolicyTests
{
    private static PushDeviceResult R(PushDeviceOutcome outcome, TimeSpan? retryAfter = null) => new(outcome, retryAfter);

    [Fact]
    public void Decide_AnyAccepted_IsSent_EvenWithRetryRejectedAndInvalidSiblings()
    {
        PushDeviceResult[] results =
        [
            R(PushDeviceOutcome.Retry),
            R(PushDeviceOutcome.Rejected),
            R(PushDeviceOutcome.InvalidToken),
            R(PushDeviceOutcome.Accepted),
        ];

        PushDeliveryVerdict verdict = PushDeliveryPolicy.Decide(results, 1);

        Assert.Equal(PushDeliveryState.Sent, verdict.State);
        Assert.Equal(string.Empty, verdict.FailureCode);
        Assert.Null(verdict.RetryDelay);
    }

    [Theory]
    [InlineData(1, 10)]
    [InlineData(2, 60)]
    [InlineData(3, 300)]
    [InlineData(4, 1800)]
    public void Decide_RetryOnly_SchedulesTheBackoffForTheAttemptCount(int attempts, int seconds)
    {
        PushDeliveryVerdict verdict = PushDeliveryPolicy.Decide([R(PushDeviceOutcome.Retry)], attempts);

        Assert.Equal(PushDeliveryState.Pending, verdict.State);
        Assert.Equal("retry", verdict.FailureCode);
        Assert.Equal(TimeSpan.FromSeconds(seconds), verdict.RetryDelay);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public void Decide_RetryAtFifthAttempt_FailsAsRetriesExhausted(int attempts)
    {
        PushDeliveryVerdict verdict = PushDeliveryPolicy.Decide([R(PushDeviceOutcome.Retry)], attempts);

        Assert.Equal(PushDeliveryState.Failed, verdict.State);
        Assert.Equal("retries_exhausted", verdict.FailureCode);
        Assert.Null(verdict.RetryDelay);
    }

    [Fact]
    public void Decide_RetryAfterHint_OnlyLengthens_AndLargestHintAmongRetriesWins()
    {
        PushDeviceResult[] hinted =
        [
            R(PushDeviceOutcome.Retry, TimeSpan.FromSeconds(1)),
            R(PushDeviceOutcome.Retry, TimeSpan.FromMinutes(10)),
        ];
        Assert.Equal(TimeSpan.FromMinutes(10), PushDeliveryPolicy.Decide(hinted, 1).RetryDelay);

        Assert.Equal(TimeSpan.FromMinutes(1), PushDeliveryPolicy.Decide([R(PushDeviceOutcome.Retry, TimeSpan.FromSeconds(1))], 2).RetryDelay);

        PushDeviceResult[] ignored =
        [
            R(PushDeviceOutcome.Retry),
            R(PushDeviceOutcome.Rejected, TimeSpan.FromHours(1)),
        ];
        Assert.Equal(TimeSpan.FromSeconds(10), PushDeliveryPolicy.Decide(ignored, 1).RetryDelay);
    }

    [Fact]
    public void Decide_RetryBeatsRejected_WhenNoDeviceAccepted()
    {
        PushDeliveryVerdict verdict = PushDeliveryPolicy.Decide([R(PushDeviceOutcome.Retry), R(PushDeviceOutcome.Rejected)], 1);

        Assert.Equal(PushDeliveryState.Pending, verdict.State);
    }

    [Fact]
    public void Decide_RejectedWithoutRetry_IsFailedRejected()
    {
        PushDeliveryVerdict verdict = PushDeliveryPolicy.Decide([R(PushDeviceOutcome.Rejected), R(PushDeviceOutcome.InvalidToken)], 1);

        Assert.Equal(PushDeliveryState.Failed, verdict.State);
        Assert.Equal("rejected", verdict.FailureCode);
        Assert.Null(verdict.RetryDelay);
    }

    [Fact]
    public void Decide_OnlyInvalidTokens_IsNoDeviceAllTokensInvalid()
    {
        PushDeliveryVerdict verdict = PushDeliveryPolicy.Decide([R(PushDeviceOutcome.InvalidToken)], 1);

        Assert.Equal(PushDeliveryState.NoDevice, verdict.State);
        Assert.Equal("all_tokens_invalid", verdict.FailureCode);
    }

    [Fact]
    public void Decide_EmptyResults_IsNoDeviceAllTokensInvalid()
    {
        PushDeliveryVerdict verdict = PushDeliveryPolicy.Decide([], 1);

        Assert.Equal(PushDeliveryState.NoDevice, verdict.State);
        Assert.Equal("all_tokens_invalid", verdict.FailureCode);
    }

    [Fact]
    public void NextDelay_KeepsTheTenSecondOneFiveThirtyMinuteSchedule()
    {
        Assert.Equal(TimeSpan.FromSeconds(10), PushDeliveryPolicy.NextDelay(1, null));
        Assert.Equal(TimeSpan.FromMinutes(1), PushDeliveryPolicy.NextDelay(2, null));
        Assert.Equal(TimeSpan.FromMinutes(5), PushDeliveryPolicy.NextDelay(3, null));
        Assert.Equal(TimeSpan.FromMinutes(30), PushDeliveryPolicy.NextDelay(4, null));
        Assert.Null(PushDeliveryPolicy.NextDelay(5, null));
        Assert.Equal(TimeSpan.FromMinutes(10), PushDeliveryPolicy.NextDelay(1, TimeSpan.FromMinutes(10)));
    }

    [Fact]
    public void FailureCodes_AreTheWireStableLiterals()
    {
        Assert.Equal("retry", PushDeliveryFailureCodes.Retry);
        Assert.Equal("retries_exhausted", PushDeliveryFailureCodes.RetriesExhausted);
        Assert.Equal("rejected", PushDeliveryFailureCodes.Rejected);
        Assert.Equal("all_tokens_invalid", PushDeliveryFailureCodes.AllTokensInvalid);
        Assert.Equal("no_device", PushDeliveryFailureCodes.NoDevice);
        Assert.Equal("provider_disabled", PushDeliveryFailureCodes.ProviderDisabled);
        Assert.Equal("stale_claim", PushDeliveryFailureCodes.StaleClaim);
        Assert.Equal("expired", PushDeliveryFailureCodes.Expired);
        Assert.Equal(5, PushDeliveryPolicy.MaxAttempts);
    }
}
