// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Host.Configuration;
using Xunit;

namespace Nx.Host.Tests.Configuration;

public sealed class HostOptionsStorageCeilingTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData("0", null)]
    [InlineData("1", 1L << 30)]
    [InlineData(" 500 ", 500L << 30)]
    public void Ceiling_IsWholeGigabytes_AndOffByDefault(string? raw, long? expected)
        => Assert.Equal(expected, HostOptions.ParseStorageCeiling(raw));

    [Theory]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("10GB")]
    [InlineData("2000000000")]
    public void Ceiling_ThatIsNotAWholeNumberInRange_StopsTheStart(string raw)
        => Assert.Throws<InvalidOperationException>(() => HostOptions.ParseStorageCeiling(raw));
}
