// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Tests.Shell.Phone;

/// <summary>The real root view in a window of a phone's size, with a stand-in for what the platform says about the keyboard.</summary>
internal sealed class PhoneKeyboardScene(Window window, AppShellView view, AppShellViewModel shell)
{
    public const int Width = 380;

    public Window Window => window;

    public AppShellView View => view;

    public AppShellViewModel Shell => shell;

    public WorkspaceViewModel Vm => shell.ActiveWorkspace!;

    public TextBox Input => this.Named<TextBox>("ComposerInput");

    /// <summary>Where the content of the app ends.</summary>
    public double ContentBottom => this.Named<Panel>("ShellContent").Bounds.Bottom;

    public static async Task RunAsync(Func<PhoneKeyboardScene, Task> body, int width = Width, int height = 760, bool workspace = true)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: workspace);
                await using (shell.ConfigureAwait(true))
                {
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = height, Content = view });
                    window.Show();
                    try
                    {
                        PhoneKeyboardScene scene = new(window, view, shell);
                        scene.Pump();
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

    public void Pump()
    {
        for (int i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            window.UpdateLayout();
        }
    }

    public void OpenConversation()
    {
        this.Vm.BackToConversationListCommand.Execute(null);
        this.Vm.ConversationList.SelectedConversation = this.Vm.ConversationList.Conversations[0];
        this.Pump();
    }

    /// <summary>The keyboard stands on the bottom of the window with this height; 0 closes it.</summary>
    public void Keyboard(double height)
    {
        view.CoverWithKeyboard(height <= 0
            ? default
            : new Rect(0, window.ClientSize.Height - height, window.ClientSize.Width, height));
        this.Pump();
    }

    /// <summary>The system makes the window itself lower or taller, as some do for the keyboard.</summary>
    public void WindowHeight(double height)
    {
        window.Height = height;
        this.Pump();
    }

    public T Named<T>(string name)
        where T : Control
        => view.GetVisualDescendants().OfType<T>().First(c => c.Name == name && c.IsEffectivelyVisible);

    public Rect InView(Visual visual)
        => new(visual.TranslatePoint(default, view)!.Value, visual.Bounds.Size);

    public Visual? Focused => TopLevel.GetTopLevel(view)!.FocusManager!.GetFocusedElement() as Visual;

    public void Click(Control control)
    {
        Point centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        this.Pump();
    }
}
