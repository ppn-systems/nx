// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Host.Configuration;
using Xunit;

namespace Nx.Host.Tests;

public sealed class ResumeAdmissionSizingTests
{
    [Theory]
    [InlineData(4096, 100, 8, null, 16)]
    [InlineData(4096, 100, 1, null, 8)]
    [InlineData(4096, 100, 2, null, 16)]
    [InlineData(4096, 20, 8, null, 2)]
    [InlineData(4096, 400, 32, null, 64)]
    [InlineData(4, 100, 8, null, 4)]
    [InlineData(1, 100, 8, null, 2)]
    [InlineData(4096, 100, 8, 5, 5)]
    public void Compute_PinsTheDocumentedTable(int maxConnections, int poolMax, int cpus, int? over, int expected)
        => Assert.Equal(expected, ResumeAdmissionSizing.Compute(maxConnections, poolMax, cpus, over));

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 1, 1)]
    [InlineData(100_000, 100_000, 1024)]
    [InlineData(-5, -5, -5)]
    public void Compute_NeverBelowTwoNorAboveSixtyFour(int maxConnections, int poolMax, int cpus)
    {
        int result = ResumeAdmissionSizing.Compute(maxConnections, poolMax, cpus, null);
        Assert.InRange(result, 2, 64);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Host=h")]
    [InlineData("Maximum Pool Size=notanumber;Password=secret-value")]
    [InlineData("this is not a connection string")]
    public void ResolvePoolMax_NoKeyBlankOrInvalid_Returns100(string? connectionString)
        => Assert.Equal(100, ResumeAdmissionSizing.ResolvePoolMax(connectionString));

    [Fact]
    public void ResolvePoolMax_ExplicitMaximumPoolSize_IsUsed()
        => Assert.Equal(40, ResumeAdmissionSizing.ResolvePoolMax("Host=h;Maximum Pool Size=40"));

    [Fact]
    public void ResolvePoolMax_DoesNotEchoTheConnectionString()
        => Assert.Equal(100, ResumeAdmissionSizing.ResolvePoolMax("Maximum Pool Size=zzz;Password=hunter2"));

    [Fact]
    public void ParseOverride_EmptyIsNull_ValidIsUsed_InvalidThrowsNamingTheVariableOnly()
    {
        Assert.Null(ResumeAdmissionSizing.ParseOverride(null));
        Assert.Null(ResumeAdmissionSizing.ParseOverride(""));
        Assert.Equal(12, ResumeAdmissionSizing.ParseOverride(" 12 "));
        Assert.Equal(256, ResumeAdmissionSizing.ParseOverride("256"));

        foreach (string bad in new[] { "0", "257", "x" })
        {
            InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => ResumeAdmissionSizing.ParseOverride(bad));
            Assert.Contains("NX_RESUME_MAX_CONCURRENT", ex.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(bad, ex.Message.Replace("NX_RESUME_MAX_CONCURRENT", string.Empty, StringComparison.Ordinal).Replace("1 to 256", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        }
    }
}
