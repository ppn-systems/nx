// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Components.Behaviors;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Conversations;

[Collection("Headless")]
public sealed class ScrollEndBehaviorHeadlessTests
{
    [Fact]
    public async Task ScrollingToTheEndOfAList_RunsTheCommand()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                int runs = 0;
                ScrollViewer viewer = new() { Content = new Border { Height = 1000 } };
                _ = viewer.SetValue(ScrollEndBehavior.CommandProperty, new RelayCommand(() => runs++));
                Window window = HeadlessWindows.Track(new Window { Width = 200, Height = 200, Content = viewer });
                window.Show();
                Settle();

                viewer.Offset = new Vector(0, 300);
                Settle();
                Assert.Equal(0, runs);

                viewer.ScrollToEnd();
                Settle();
                Assert.True(runs > 0);

                window.Close();
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
    }
}
