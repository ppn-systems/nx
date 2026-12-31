// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Performance;

/// <summary>The app over the fake workspace in a window, with a clock that moves only when a frame is drawn here.</summary>
internal sealed class PerformanceScene(Window window, AppShellView view, AppShellViewModel shell, FakeTimeProvider time, FakeClipboardService clipboard)
{
    public AppShellViewModel Shell => shell;

    public AppShellView View => view;

    public WorkspaceViewModel Vm => shell.ActiveWorkspace!;

    public FakeTimeProvider Time => time;

    public FakeClipboardService Clipboard => clipboard;

    public static async Task RunAsync(Func<PerformanceScene, Task> body, int width = 1200, int height = 420, IWorkspaceSession? session = null, FakeTimeProvider? clock = null,
        IServerConnectionGateway? gateway = null, Func<TimeSpan>? sinceBoot = null, string? deviceName = null, string? operatingSystem = null)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = clock ?? new(new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero));
                FakeClipboardService clipboard = new();
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: session is null, clipboardService: clipboard,
                    connectionGateway: gateway, sinceBoot: sinceBoot, deviceName: deviceName, operatingSystem: operatingSystem);
                await using (shell.ConfigureAwait(true))
                {
                    if (session is not null)
                    {
                        await shell.AttachSessionAsync(session).ConfigureAwait(true);
                    }

                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = height, Content = view });
                    window.Show();
                    try
                    {
                        PerformanceScene scene = new(window, view, shell, time, clipboard);
                        scene.Settle();
                        await body(scene).ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    /// <summary>One frame, <paramref name="milliseconds"/> after the one before.</summary>
    public void Frame(int milliseconds = 16)
    {
        time.Advance(TimeSpan.FromMilliseconds(milliseconds));
        Draw(window);
    }

    /// <summary>Ticks until one more frame of <paramref name="of"/> was drawn, and so told to whoever asked for it.</summary>
    public static void Draw(TopLevel of)
    {
        bool drawn = false;
        of.RequestAnimationFrame(_ => drawn = true);
        for (int i = 0; !drawn && i < 50; i++)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.True(drawn);
    }

    public void Settle()
    {
        for (int i = 0; i < 6; i++)
        {
            this.Frame();
            window.UpdateLayout();
        }
    }

    public void Start()
    {
        shell.Performance.StartCommand.Execute(null);
        this.Settle();
    }

    /// <summary>Stops and returns the numbers.</summary>
    public Dictionary<string, string> Stop()
    {
        shell.Performance.StopCommand.Execute(null);
        return PerformanceRecorderTests.Parse(shell.Performance.Report);
    }

    /// <summary>The scroll viewer of the named list, or the first one that can scroll below a view.</summary>
    public ScrollViewer ScrollerOf<T>(string? name = null)
        where T : Control
        => view.GetVisualDescendants().OfType<T>()
            .Where(c => (name is null || c.Name == name) && c.IsEffectivelyVisible)
            .SelectMany(static c => c.GetVisualDescendants().OfType<ScrollViewer>())
            .First(static s => s.IsEffectivelyVisible && s.Extent.Height > s.Viewport.Height + 8);

    public IEnumerable<ScrollViewer> ScrollersInView()
        => [.. view.GetVisualDescendants().OfType<ScrollViewer>().Where(static s => s.IsEffectivelyVisible && s.Extent.Height > s.Viewport.Height + 8)];

    /// <summary>Moves a list and draws the frame that shows it.</summary>
    public void Scroll(ScrollViewer scroller)
    {
        double to = scroller.Offset.Y >= 6 ? scroller.Offset.Y - 6 : scroller.Offset.Y + 6;
        scroller.Offset = new Vector(scroller.Offset.X, to);
        this.Frame();
    }
}
