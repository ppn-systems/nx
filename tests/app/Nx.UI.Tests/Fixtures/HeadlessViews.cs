// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Tests.Fixtures;

/// <summary>What the headless view tests share: the layout pump, a shown window and a Showcase workspace.</summary>
internal static class HeadlessViews
{
    public static void Pump()
    {
        for (int i = 0; i < 12; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    /// <summary>Shows the view in a window of its own until the result is disposed.</summary>
    public static IDisposable Show(Control view, double width, double height)
    {
        Window window = HeadlessWindows.Track(new Window { Width = width, Height = height, Content = view });
        window.Show();
        Pump();
        return new Shown(window);
    }

    /// <summary>Runs the body on the shared session, over an initialized workspace of the Showcase session.</summary>
    public static async Task InShowcaseAsync(
        FakeTimeProvider time,
        Func<WorkspaceViewModel, ShowcaseWorkspaceSession, Task> body,
        bool compact = false,
        LocalizationService? localization = null,
        Action<ShowcaseWorkspaceSession>? arrange = null)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                ShowcaseWorkspaceSession showcase = new(time);
                arrange?.Invoke(showcase);
                await using (showcase.ConfigureAwait(true))
                {
                    WorkspaceViewModel vm = new(showcase, new SynchronousUIDispatcher(), localization ?? new LocalizationService(), new InMemoryFilePickerService(), time);
                    await using (vm.ConfigureAwait(true))
                    {
                        vm.SetCompactLayout(compact);
                        await vm.InitializeAsync().ConfigureAwait(true);
                        await body(vm, showcase).ConfigureAwait(true);
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private sealed class Shown(Window window) : IDisposable
    {
        public void Dispose() => window.Close();
    }
}
