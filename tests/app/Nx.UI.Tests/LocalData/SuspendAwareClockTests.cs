// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Nx.UI.Core.Platform;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.LocalData;

/// <summary>The clock that goes on while a device sleeps, and that the shell takes when nothing else is given.</summary>
[Collection("Headless")]
public sealed class SuspendAwareClockTests
{
    [Fact]
    public void TheClock_IsReadFromTheSystem()
    {
        TimeSpan first = SuspendAwareClock.SinceBoot();

        Assert.True(first > TimeSpan.Zero);
        Assert.True(SuspendAwareClock.SinceBoot() >= first);

        // Linux says the same time, the sleep included, in the first number of this file.
        if (OperatingSystem.IsLinux())
        {
            double seconds = double.Parse(File.ReadAllText("/proc/uptime").Split(' ')[0], CultureInfo.InvariantCulture);
            Assert.InRange(SuspendAwareClock.SinceBoot().TotalSeconds, seconds - 30, seconds + 30);
        }
    }

    [SingleThreadFact]
    public async Task TheShell_CountsWithThatClock()
    {
        AppShellViewModel shell = FakeWorkspaceShell.Create(new SingleThreadUIDispatcher());
        await using (shell.ConfigureAwait(true))
        {
            // No head passes a clock: the default is what every build of the app runs with.
            Func<TimeSpan> clock = (Func<TimeSpan>)typeof(AppShellViewModel)
                .GetField("_sinceBoot", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(shell)!;

            Assert.Equal(typeof(SuspendAwareClock), clock.Method.DeclaringType);
            Assert.Equal(nameof(SuspendAwareClock.SinceBoot), clock.Method.Name);
        }
    }
}
