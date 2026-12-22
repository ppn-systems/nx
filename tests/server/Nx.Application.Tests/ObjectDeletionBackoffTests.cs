// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Retention;
using Xunit;

namespace Nx.Application.Tests;

public sealed class ObjectDeletionBackoffTests
{
    [Theory]
    [InlineData(int.MinValue, 2)]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    [InlineData(8, 256)]
    [InlineData(9, 360)]
    [InlineData(16, 360)]
    [InlineData(17, 360)]
    [InlineData(500, 360)]
    [InlineData(int.MaxValue, 360)]
    public void Delay_DoublesFromTwoMinutes_AndIsCappedAtSixHours(int failedAttempts, int expectedMinutes)
        => Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), ObjectDeletionBackoff.Delay(failedAttempts));

    [Fact]
    public void Cap_IsSixHours()
        => Assert.Equal(TimeSpan.FromHours(6), ObjectDeletionBackoff.Cap);
}
