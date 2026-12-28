// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Satellites.Runtime.Hosting;
using Xunit;

namespace Nx.Satellites.Runtime.Tests;

/// <summary>Sends real signals to the test process, so it runs only where a signal can be sent.</summary>
public sealed class StopSignalsTests
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData("TERM", 15)]
    [InlineData("INT", 2)]
    public async Task Signal_CancelsTheToken_AndTheProcessLivesOn(string signal, int number)
    {
        if (!OperatingSystem.IsLinux() || await IsIgnoredAsync(number).ConfigureAwait(true))
        {
            // A signal the parent told this process to ignore is never delivered to it.
            return;
        }

        using StopSignals stop = new();
        TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using CancellationTokenRegistration registration = stop.Token.Register(stopped.SetResult);
        Assert.False(stop.Token.IsCancellationRequested);

        using Process kill = Process.Start("kill", ["-" + signal, Environment.ProcessId.ToString(CultureInfo.InvariantCulture)]);
        await kill.WaitForExitAsync().ConfigureAwait(true);

        await stopped.Task.WaitAsync(s_wait).ConfigureAwait(true);
    }

    private static async Task<bool> IsIgnoredAsync(int number)
    {
        string[] lines = await File.ReadAllLinesAsync("/proc/self/status").ConfigureAwait(false);
        string mask = lines.Single(static l => l.StartsWith("SigIgn:", StringComparison.Ordinal))["SigIgn:".Length..].Trim();
        return (ulong.Parse(mask, NumberStyles.HexNumber, CultureInfo.InvariantCulture) & (1UL << (number - 1))) != 0;
    }
}
