// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Performance;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Performance;

/// <summary>The page's view model with no window: what hears the frames is a stand-in.</summary>
public sealed class PerformanceViewModelTests
{
    [Fact]
    public async Task ARun_EndsAfterFiveMinutes_AndKeepsItsNumbersUntilTheyAreDropped()
    {
        FakeTimeProvider time = new();
        AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time);
        await using (shell.ConfigureAwait(true))
        {
            PerformanceViewModel page = shell.Performance;
            using Heard heard = new();
            page.Probe = _ => heard;
            shell.Settings.IsOpen = true;

            page.StartCommand.Execute(null);
            Assert.True(page.IsMeasuring);
            Assert.False(shell.Settings.IsOpen);
            Assert.False(page.StartCommand.CanExecute(null));

            time.Advance(PerformanceViewModel.Longest - TimeSpan.FromMilliseconds(1));
            Assert.True(page.IsMeasuring);
            time.Advance(TimeSpan.FromMilliseconds(1));

            Assert.False(page.IsMeasuring);
            Assert.True(heard.IsDisposed);
            Assert.Null(page.Measurement);
            Assert.Equal("300", PerformanceRecorderTests.Parse(page.Report)["seconds"]);

            page.Drop();

            Assert.False(page.HasReport);
            page.Refresh();
            Assert.False(page.HasReport);
        }
    }

    [Fact]
    public async Task WithNothingToHearTheFrames_NothingStarts()
    {
        AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher());
        await using (shell.ConfigureAwait(true))
        {
            shell.Settings.IsOpen = true;

            shell.Performance.StartCommand.Execute(null);

            Assert.False(shell.Performance.IsMeasuring);
            Assert.True(shell.Settings.IsOpen);
        }
    }

    private sealed class Heard : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => this.IsDisposed = true;
    }
}
