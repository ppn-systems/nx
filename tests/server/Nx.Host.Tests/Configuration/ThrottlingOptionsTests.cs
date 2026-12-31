// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Host.Configuration;
using Xunit;

namespace Nx.Host.Tests.Configuration;

public sealed class ThrottlingOptionsTests
{
    [Fact]
    public void Parse_NullEmptyAndWhitespace_UsePerConnectionDefaults()
    {
        ThrottlingOptions options = ThrottlingOptions.Parse(null, "", "  ", null, null);
        Assert.Equal(600, options.MaxConnectionsPerIp);
        Assert.Equal(1500, options.ConnectAttemptsPerWindow);
        Assert.Equal(64, options.RateLimitCapacity);
        Assert.Equal(32, options.RateLimitRefillPerSecond);
        Assert.Equal(100, options.RateLimitAggregateMultiplier);
    }

    [Fact]
    public void Parse_ValidValues_AreUsed()
    {
        ThrottlingOptions options = ThrottlingOptions.Parse(" 3 ", "100", "7", "9", "250");
        Assert.Equal(3, options.MaxConnectionsPerIp);
        Assert.Equal(100, options.ConnectAttemptsPerWindow);
        Assert.Equal(7, options.RateLimitCapacity);
        Assert.Equal(9, options.RateLimitRefillPerSecond);
        Assert.Equal(250, options.RateLimitAggregateMultiplier);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("10001")]
    public void Parse_InvalidPerIp_ThrowsNamingTheVariableOnly(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        AssertRejected(() => ThrottlingOptions.Parse(value, null, null, null, null), ThrottlingOptions.MaxConnectionsPerIpVariable, value);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("1000001")]
    public void Parse_InvalidWindow_ThrowsNamingTheVariableOnly(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        AssertRejected(() => ThrottlingOptions.Parse(null, value, null, null, null), ThrottlingOptions.ConnectAttemptsVariable, value);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("1000001")]
    public void Parse_InvalidCapacity_ThrowsNamingTheVariableOnly(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        AssertRejected(() => ThrottlingOptions.Parse(null, null, value, null, null), ThrottlingOptions.RateLimitCapacityVariable, value);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("100001")]
    public void Parse_InvalidRefill_ThrowsNamingTheVariableOnly(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        AssertRejected(() => ThrottlingOptions.Parse(null, null, null, value, null), ThrottlingOptions.RateLimitRefillVariable, value);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("10001")]
    public void Parse_InvalidAggregateMultiplier_ThrowsNamingTheVariableOnly(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        AssertRejected(() => ThrottlingOptions.Parse(null, null, null, null, value), ThrottlingOptions.RateLimitAggregateMultiplierVariable, value);
    }

    [Fact]
    public void Parse_AggregateMultiplierZero_IsAccepted()
    {
        ThrottlingOptions options = ThrottlingOptions.Parse(null, null, null, null, "0");
        Assert.Equal(0, options.RateLimitAggregateMultiplier);
    }

    [Fact]
    public void TrackedEndpointBudget_ScalesWithMaxConnectionsAndClamps()
    {
        Assert.Equal(1_048_576, ThrottlingOptions.TrackedEndpointBudget(4096));
        Assert.Equal(100_000, ThrottlingOptions.TrackedEndpointBudget(1));
        Assert.Equal(4_000_000, ThrottlingOptions.TrackedEndpointBudget(100_000));
    }

    private static void AssertRejected(Func<ThrottlingOptions> parse, string variable, string value)
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(parse);
        Assert.Contains(variable, ex.Message, StringComparison.Ordinal);

        // A lone "0" is also part of the stated range, so only longer or non-numeric input can prove the value is not echoed.
        if (value.Length > 1)
        {
            Assert.DoesNotContain(value, ex.Message.Replace(variable, string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        }
    }
}
