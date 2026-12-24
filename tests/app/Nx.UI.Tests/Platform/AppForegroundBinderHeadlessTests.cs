// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Nx.Shell.Platform;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Platform;

[Collection("Headless")]
public sealed class AppForegroundBinderHeadlessTests
{
    [Fact]
    public Task TheWindow_IsInFront_OnlyWhileShownAndNotMinimised()
        => SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                bool inFront = false;
                Window window = HeadlessWindows.Track(new Window());
                AppForegroundBinder.BindWindow(window, value => inFront = value);

                window.Show();
                window.Activate();
                Dispatcher.UIThread.RunJobs();
                Assert.True(inFront);

                window.WindowState = WindowState.Minimized;
                Dispatcher.UIThread.RunJobs();
                Assert.False(inFront);

                window.WindowState = WindowState.Normal;
                Dispatcher.UIThread.RunJobs();
                Assert.True(inFront);

                window.Hide();
                Dispatcher.UIThread.RunJobs();
                Assert.False(inFront);

                window.Show();
                window.Activate();
                Dispatcher.UIThread.RunJobs();
                Assert.True(inFront);

                window.Close();
                Dispatcher.UIThread.RunJobs();
                Assert.False(inFront);
            },
            CancellationToken.None);

    [Fact]
    public Task TheWindow_ReportsOnceItHasOpened()
        => SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                List<bool> reports = [];
                Window window = HeadlessWindows.Track(new Window());
                AppForegroundBinder.BindWindow(window, reports.Add);
                int beforeOpened = -1;
                window.Opened += (_, _) => beforeOpened = reports.Count;

                window.Show();

                // Showing reports the change of visibility; the report of "opened" comes on top of it.
                Assert.Equal(2, beforeOpened);
                window.Close();
                Dispatcher.UIThread.RunJobs();
            },
            CancellationToken.None);

    [Theory]
    [InlineData(true, WindowState.Normal, true, true)]
    [InlineData(true, WindowState.Maximized, true, true)]
    [InlineData(true, WindowState.FullScreen, true, true)]
    [InlineData(true, WindowState.Normal, false, false)]
    [InlineData(true, WindowState.Minimized, true, false)]
    [InlineData(false, WindowState.Normal, true, false)]
    public void TheRule_AsksForVisibleNotMinimisedAndActive(bool isVisible, WindowState state, bool isActive, bool expected)
        => Assert.Equal(expected, AppForegroundBinder.IsInFront(isVisible, state, isActive));

    [Theory]
    [InlineData(ActivationKind.Background, false, true)]
    [InlineData(ActivationKind.Background, true, true)]
    [InlineData(ActivationKind.Reopen, false, false)]
    [InlineData(ActivationKind.File, true, false)]
    public void ALifetimeEvent_CountsOnlyForTheBackground(ActivationKind kind, bool inFront, bool reported)
    {
        List<bool> reports = [];

        AppForegroundBinder.ReportBackground(new ActivatedEventArgs(kind), inFront, reports.Add);

        Assert.Equal(reported ? [inFront] : [], reports);
    }
}
