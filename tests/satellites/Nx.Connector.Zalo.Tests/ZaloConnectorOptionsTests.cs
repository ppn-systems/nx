// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Connector.Zalo.Configuration;
using Xunit;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloConnectorOptionsTests
{
    private const string Variable = "NX_ZALO_CALL_TIMEOUT_SECONDS";

    internal static Func<string, string?> Env(string? callTimeout = null)
    {
        Dictionary<string, string> values = new()
        {
            [ZaloConnectorOptions.PostgresVariable] = "Host=localhost",
            [ZaloConnectorOptions.SecretKeyVariable] = Convert.ToBase64String(new byte[32]),
        };
        if (callTimeout is not null)
        {
            values[Variable] = callTimeout;
        }

        return name => values.GetValueOrDefault(name);
    }

    [Fact]
    public void CallTimeout_DefaultsTo30Seconds()
        => Assert.Equal(TimeSpan.FromSeconds(30), ZaloConnectorOptions.Load(Env()).CallTimeout);

    [Fact]
    public void CallTimeout_ReadsNxZaloCallTimeoutSeconds()
        => Assert.Equal(TimeSpan.FromSeconds(12), ZaloConnectorOptions.Load(Env("12")).CallTimeout);

    [Theory]
    [InlineData("0")]
    [InlineData("abc")]
    public void CallTimeout_ZeroOrNonNumeric_ThrowsNamingTheVariable(string value)
    {
        ZaloConfigurationException ex = Assert.Throws<ZaloConfigurationException>(() => ZaloConnectorOptions.Load(Env(value)));

        Assert.Contains(Variable, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(value, ex.Message.Replace(Variable, string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void CallTimeout_Above40Seconds_ThrowsNamingTheVariable()
    {
        ZaloConfigurationException ex = Assert.Throws<ZaloConfigurationException>(() => ZaloConnectorOptions.Load(Env("41")));

        Assert.Contains(Variable, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("41", ex.Message, StringComparison.Ordinal);
        Assert.Equal(TimeSpan.FromSeconds(40), ZaloConnectorOptions.Load(Env("40")).CallTimeout);
    }
}
