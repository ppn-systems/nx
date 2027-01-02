// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Satellites.Runtime.Configuration;
using Xunit;

namespace Nx.Satellites.Runtime.Tests;

/// <summary>The settings every connector reads; the limits of the two platform variables belong to them.</summary>
public sealed class ConnectorSettingsTests
{
    private const string Sweep = "NX_SAMPLE_SWEEP_SECONDS";
    private const string Timeout = "NX_SAMPLE_CALL_TIMEOUT_SECONDS";

    [Fact]
    public void Unset_TakesTheDefaults()
    {
        ConnectorSettings settings = Load(new() { [ConnectorSettings.PostgresVariable] = "Host=db.test" });

        Assert.Equal("Host=db.test", settings.ConnectionString);
        Assert.Equal("production", settings.Environment);
        Assert.Equal(TimeSpan.FromSeconds(30), settings.SweepInterval);
        Assert.Equal(TimeSpan.FromSeconds(30), settings.CallTimeout);
    }

    [Fact]
    public void Set_IsReadFromTheGivenNames_UpToTheLimits()
    {
        ConnectorSettings settings = Load(new()
        {
            [ConnectorSettings.PostgresVariable] = "Host=db.test",
            [ConnectorSettings.EnvironmentVariable] = "Development",
            [Sweep] = "120",
            [Timeout] = "40",
        });

        Assert.Equal("Development", settings.Environment);
        Assert.Equal(TimeSpan.FromSeconds(120), settings.SweepInterval);
        Assert.Equal(TimeSpan.FromSeconds(40), settings.CallTimeout);
        Assert.DoesNotContain("db.test", settings.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Sweep, "121")]
    [InlineData(Timeout, "41")]
    [InlineData(Timeout, "0")]
    public void OverALimit_NamesTheVariable(string variable, string value)
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Load(new() { [ConnectorSettings.PostgresVariable] = "Host=db.test", [variable] = value }));

        Assert.Contains(variable, error.Message, StringComparison.Ordinal);
    }

    private static ConnectorSettings Load(Dictionary<string, string> values)
        => ConnectorSettings.Load(
            new EnvironmentReader(name => values.TryGetValue(name, out string? value) ? value : null, static message => new InvalidOperationException(message)),
            Sweep,
            Timeout);
}
