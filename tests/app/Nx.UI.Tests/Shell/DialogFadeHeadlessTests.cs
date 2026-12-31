// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Nx.Shell.Theme;
using Nx.UI.Components.Behaviors;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Shell;

/// <summary>A dialog fades in each time it is shown, however it was hidden.</summary>
[Collection("Headless")]
public sealed class DialogFadeHeadlessTests
{
    [Fact]
    public Task ADialog_FadesInAtEveryOpening()
        => SharedHeadlessSession.Instance.Dispatch(() =>
        {
            Border dialog = new() { IsVisible = false };
            DialogBehavior.SetIsDialog(dialog, true);
            Panel holder = new() { Children = { dialog } };
            Window window = HeadlessWindows.Track(new Window { Width = 300, Height = 300, Content = holder });

            // So long that a dialog that has just opened is still close to unseen.
            window.Resources["Nx.Motion.Dialog"] = TimeSpan.FromMinutes(5);
            window.Resources["Nx.Motion.Easing"] = new LinearEasing();
            window.Show();

            // By itself, and by what holds it.
            foreach (Control hidden in new Control[] { dialog, dialog, holder, holder })
            {
                dialog.IsVisible = true;
                hidden.IsVisible = true;
                Tick();
                Assert.InRange(dialog.Opacity, 0, 0.1);

                hidden.IsVisible = false;
                Tick();
                Assert.Equal(1, dialog.Opacity);
            }

            window.Close();
        }, CancellationToken.None);

    // The tokens come with the app's styles: without them the fade would silently not run.
    [Fact]
    public Task ADialog_FadesInWithTheAppsOwnStyles()
        => SharedHeadlessSession.Instance.Dispatch(() =>
        {
            Border dialog = new();
            DialogBehavior.SetIsDialog(dialog, true);
            Window window = HeadlessWindows.Track(new Window { Width = 300, Height = 300 });
            window.Styles.Add(new ClientStyles());
            window.Show();

            window.Content = dialog;
            Tick();

            Assert.InRange(dialog.Opacity, 0, 0.9);
            window.Close();
        }, CancellationToken.None);

    private static void Tick()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        Dispatcher.UIThread.RunJobs();
    }
}
