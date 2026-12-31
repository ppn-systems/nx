// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Omnichannel.Messaging;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Messaging.Delivery;

/// <summary>Decision tables of the pure <see cref="OutboundDeliveryPolicy"/>.</summary>
public sealed class OutboundDeliveryPolicyTests
{
    private static readonly DateTimeOffset s_now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Theory]
    [InlineData(0, 30)]
    [InlineData(1, 30)]
    [InlineData(2, 120)]
    [InlineData(3, 600)]
    [InlineData(4, 600)]
    [InlineData(99, 600)]
    public void RetryDelay_FollowsTheBackoffTable(int attempts, int seconds)
        => Assert.Equal(TimeSpan.FromSeconds(seconds), OutboundDeliveryPolicy.RetryDelay(attempts));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void NextAttemptAt_RetryableBelowCeiling_AddsTheDelay(int attempts)
        => Assert.Equal(s_now + OutboundDeliveryPolicy.RetryDelay(attempts), OutboundDeliveryPolicy.NextAttemptAt(s_now, attempts, retryable: true));

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void NextAttemptAt_AtOrPastCeiling_ReturnsNull(int attempts)
        => Assert.Null(OutboundDeliveryPolicy.NextAttemptAt(s_now, attempts, retryable: true));

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void NextAttemptAt_NotRetryable_ReturnsNull(int attempts)
        => Assert.Null(OutboundDeliveryPolicy.NextAttemptAt(s_now, attempts, retryable: false));

    [Theory]
    [InlineData(OutboundPart.Attachment, true, true)]
    [InlineData(OutboundPart.Attachment, false, true)]
    [InlineData(OutboundPart.Text, true, false)]
    [InlineData(OutboundPart.Text, false, false)]
    [InlineData(OutboundPart.Whole, true, true)]
    [InlineData(OutboundPart.Whole, false, false)]
    [InlineData((OutboundPart)7, true, true)]
    [InlineData((OutboundPart)7, false, false)]
    public void SendsAttachment_DecidesByPartThenByAttachment(OutboundPart part, bool hasAttachment, bool expected)
        => Assert.Equal(expected, OutboundDeliveryPolicy.SendsAttachment(part, hasAttachment ? Guid.CreateVersion7() : null));

    [Fact]
    public void Constants_AreTheValuesTheConnectorsShipped()
    {
        Assert.Equal(20, OutboundDeliveryPolicy.ClaimLimit);
        Assert.Equal(4, OutboundDeliveryPolicy.MaxAttempts);
        Assert.Equal(TimeSpan.FromMinutes(15), OutboundDeliveryPolicy.ClaimLease);
        Assert.Equal(TimeSpan.FromMinutes(10), OutboundDeliveryPolicy.SendLease);
    }
}
