// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Host.Configuration;
using Xunit;

namespace Nx.Host.Tests;

public sealed class ThrottlingOptionsTests
{
    [Fact]
    public void Parse_NullEmptyAndWhitespace_UseOfficeSizedDefaults()
    {
        ThrottlingOptions options = ThrottlingOptions.Parse(null, "", "  ", null);
        Assert.Equal(600, options.MaxConnectionsPerIp);
        Assert.Equal(1500, options.ConnectAttemptsPerWindow);
        Assert.Equal(1500, options.RateLimitCapacity);
        Assert.Equal(200, options.RateLimitRefillPerSecond);
    }

    [Fact]
    public void Parse_ValidValues_AreUsed()
    {
        ThrottlingOptions options = ThrottlingOptions.Parse(" 3 ", "100", "7", "9");
        Assert.Equal(3, options.MaxConnectionsPerIp);
        Assert.Equal(100, options.ConnectAttemptsPerWindow);
        Assert.Equal(7, options.RateLimitCapacity);
        Assert.Equal(9, options.RateLimitRefillPerSecond);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("10001")]
    public void Parse_InvalidPerIp_ThrowsNamingTheVariableOnly(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        AssertRejected(() => ThrottlingOptions.Parse(value, null, null, null), ThrottlingOptions.MaxConnectionsPerIpVariable, value);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("1000001")]
    public void Parse_InvalidWindow_ThrowsNamingTheVariableOnly(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        AssertRejected(() => ThrottlingOptions.Parse(null, value, null, null), ThrottlingOptions.ConnectAttemptsVariable, value);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("1000001")]
    public void Parse_InvalidCapacity_ThrowsNamingTheVariableOnly(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        AssertRejected(() => ThrottlingOptions.Parse(null, null, value, null), ThrottlingOptions.RateLimitCapacityVariable, value);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("100001")]
    public void Parse_InvalidRefill_ThrowsNamingTheVariableOnly(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        AssertRejected(() => ThrottlingOptions.Parse(null, null, null, value), ThrottlingOptions.RateLimitRefillVariable, value);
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
