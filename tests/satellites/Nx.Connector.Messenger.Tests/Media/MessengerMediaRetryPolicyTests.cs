// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Connector.Messenger.Inbound;
using Xunit;

namespace Nx.Connector.Messenger.Tests.Media;

public sealed class MessengerMediaRetryPolicyTests
{
    [Theory]
    [InlineData(1, 15)]
    [InlineData(2, 30)]
    [InlineData(3, 60)]
    [InlineData(4, 120)]
    public void DelayAfterAttempt_DoublesFrom15Seconds(int attempt, int seconds)
        => Assert.Equal(TimeSpan.FromSeconds(seconds), MessengerMediaRetryPolicy.Default.DelayAfterAttempt(attempt));

    [Fact]
    public void TotalOfTheWaits_StaysInsideTheHostHold()
    {
        double total = 0;
        for (int attempt = 1; attempt < MessengerMediaRetryPolicy.Default.MaxAttempts; attempt++)
        {
            total += MessengerMediaRetryPolicy.Default.DelayAfterAttempt(attempt).TotalSeconds;
        }

        Assert.Equal(225, total);
        Assert.True(total < TimeSpan.FromMinutes(10).TotalSeconds);
    }

    [Fact]
    public void IsExhausted_AtTheFifthAttempt()
    {
        Assert.False(MessengerMediaRetryPolicy.Default.IsExhausted(4));
        Assert.True(MessengerMediaRetryPolicy.Default.IsExhausted(5));
    }

    [Fact]
    public void DelayAfterAttempt_RejectsNonPositiveAttempts()
        => _ = Assert.Throws<ArgumentOutOfRangeException>(() => MessengerMediaRetryPolicy.Default.DelayAfterAttempt(0));
}
