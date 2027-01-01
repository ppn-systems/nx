// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Tests.Fixtures.Scenes;

/// <summary>
/// A conversation view over a view model, shown in a window on the shared headless session. The view model is
/// disposed when the body ends.
/// </summary>
internal sealed class ConversationViewHost(Window window, ConversationTimelineView view, WorkspaceViewModel workspace)
{
    public Window Window => window;

    public ConversationTimelineView View => view;

    public WorkspaceViewModel Workspace => workspace;

    public static Task RunAsync(WorkspaceViewModel workspace, Func<ConversationViewHost, Task> body, int width = 900)
        => RunAsync(() => Task.FromResult(workspace), body, width);

    /// <summary>
    /// Opens the workspace and shows it in one dispatch: the next dispatch has a new dispatcher, and what the first one
    /// still has to deliver never arrives there.
    /// </summary>
    public static async Task RunAsync(Func<Task<WorkspaceViewModel>> open, Func<ConversationViewHost, Task> body, int width = 900)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                WorkspaceViewModel workspace = await open().ConfigureAwait(true);

                // Disposed here: the views still listen to the view model, and they belong to this thread.
                await using (workspace.ConfigureAwait(true))
                {
                    ConversationTimelineView view = new() { DataContext = workspace };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = 700, Content = view });
                    window.Show();
                    try
                    {
                        ConversationViewHost host = new(window, view, workspace);
                        host.Pump();
                        await body(host).ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    public void Pump()
    {
        for (int i = 0; i < 8; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    public T Find<T>(string name)
        where T : Control
        => view.GetVisualDescendants().OfType<T>().First(c => c.Name == name);
}
