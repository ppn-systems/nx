// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Shell;
using Nx.Shell.Platform;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Shell.Phone;

/// <summary>What the platform says about the keyboard reaches the root view the application makes.</summary>
[Collection("Headless")]
public sealed class KeyboardWiringHeadlessTests
{
    [Fact]
    public Task TheRootViewOfTheApplication_FollowsWhatAHeadReports()
        => PhoneKeyboardScene.RunAsync(s =>
        {
            KeyboardHost.Report(new Rect(0, 460, 380, 300));
            try
            {
                // Made while the keyboard is open, as after an activity was created again.
                AppShellView root = ShellApplication.CreateRootView(s.Shell);
                s.Window.Content = root;
                s.Pump();
                Panel content = root.GetVisualDescendants().OfType<Panel>().First(static p => p.Name == "ShellContent");
                Assert.Equal(460, content.Bounds.Bottom);

                KeyboardHost.Report(new Rect(0, 420, 380, 340));
                s.Pump();
                Assert.Equal(420, content.Bounds.Bottom);

                KeyboardHost.Report(default);
                s.Pump();
                Assert.Equal(760, content.Bounds.Bottom);
            }
            finally
            {
                KeyboardHost.Report(default);
            }

            return Task.CompletedTask;
        });

    // As on iOS, where no head reports: the view follows the input pane of the window it is put in.
    [Fact]
    public Task ARootViewPutInAWindow_FollowsTheInputPaneOfThatWindow()
        => PhoneKeyboardScene.RunAsync(s =>
        {
            IInputPane pane = Substitute.For<IInputPane>();
            AppShellView root = new() { DataContext = s.Shell };
            using (KeyboardBinder.Bind(root, window => window == s.Window ? pane : null))
            {
                s.Window.Content = root;
                s.Pump();
                Panel content = root.GetVisualDescendants().OfType<Panel>().First(static p => p.Name == "ShellContent");

                pane.StateChanged += Raise.EventWith(pane, new InputPaneStateEventArgs(InputPaneState.Open, null, new Rect(0, 460, 380, 300)));
                s.Pump();
                Assert.Equal(460, content.Bounds.Bottom);

                pane.StateChanged += Raise.EventWith(pane, new InputPaneStateEventArgs(InputPaneState.Closed, null, default));
                s.Pump();
                Assert.Equal(760, content.Bounds.Bottom);
            }

            return Task.CompletedTask;
        });

    [Fact]
    public Task AnInputPane_CoversWhileItIsOpen_UntilItIsNoLongerFollowed()
        => SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                IInputPane pane = Substitute.For<IInputPane>();
                List<Rect> covered = [];
                Rect end = new(0, 500, 390, 344);

                using (KeyboardBinder.Follow(pane, covered.Add))
                {
                    pane.StateChanged += Raise.EventWith(pane, new InputPaneStateEventArgs(InputPaneState.Open, null, end));
                    pane.StateChanged += Raise.EventWith(pane, new InputPaneStateEventArgs(InputPaneState.Closed, end, end));
                }

                pane.StateChanged += Raise.EventWith(pane, new InputPaneStateEventArgs(InputPaneState.Open, null, end));

                Assert.Equal<Rect>([end, default], covered);
            },
            default);
}
