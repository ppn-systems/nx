// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards keeping the Zalo supervisor tests free of timing races.</summary>
public sealed partial class ZaloSupervisorTestDeterminismTests
{
    [GeneratedRegex(@"Task\.Delay\(\s*(?!Timeout\.InfiniteTimeSpan)")]
    private static partial Regex FiniteDelay();

    private static string Read()
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, "tests/satellites/Nx.Connector.Zalo.Tests/ZaloConnectorSupervisorTests.cs"));

    [Fact]
    public void SupervisorTests_NeverSleepOnTheRealClock()
    {
        string text = Read();

        Assert.DoesNotContain("Thread.Sleep(", text, StringComparison.Ordinal);
        Assert.False(FiniteDelay().IsMatch(text), "A finite Task.Delay was found.");
    }

    [Fact]
    public void SupervisorTests_ClearReceivedCalls_IsAlwaysPrecededByTheSettleBarrier()
    {
        string text = Read();
        int index = 0;
        int found = 0;
        while ((index = text.IndexOf("ClearReceivedCalls(", index, StringComparison.Ordinal)) >= 0)
        {
            found++;
            int barrier = text.LastIndexOf("WaitUntilSettledAsync(", index, StringComparison.Ordinal);
            int sweep = text.LastIndexOf("SweepAsync(", index, StringComparison.Ordinal);
            Assert.True(barrier >= 0 && barrier > sweep, $"ClearReceivedCalls at offset {index} is not preceded by WaitUntilSettledAsync after the sweep.");
            index += 1;
        }

        Assert.True(found > 0);
    }

    [Fact]
    public void SupervisorTests_StopRuntimesInAsyncDispose()
    {
        string text = Read();
        Assert.Contains("IAsyncLifetime", text, StringComparison.Ordinal);

        int method = text.IndexOf("Task DisposeAsync()", StringComparison.Ordinal);
        Assert.True(method >= 0);
        int end = text.IndexOf("public void Dispose()", method, StringComparison.Ordinal);
        Assert.True(end > method);
        string body = text[method..end];

        Assert.Contains("StopAllAsync(", body, StringComparison.Ordinal);
        Assert.Equal(text.IndexOf("StopAllAsync(", StringComparison.Ordinal), text.LastIndexOf("StopAllAsync(", StringComparison.Ordinal));
    }
}
