// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Components.Views.Settings;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Settings;

/// <summary>The signed-in devices card in the real app view, over the fake account.</summary>
[Collection("Headless")]
public sealed class DeviceSessionsViewHeadlessTests
{
    [Theory]
    [InlineData(1200, false)]
    [InlineData(390, true)]
    public async Task OpeningTheSection_ShowsTheDevices_TheBadgeAndTheButtons(int width, bool compact)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 24, 3, 0, 0, TimeSpan.Zero));
                AppShellView view = new();
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: true);
                await using (shell.ConfigureAwait(true))
                {
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = 800, Content = view });
                    window.Show();
                    try
                    {
                        Settle();
                        Assert.Equal(compact, shell.IsCompactLayout);

                        shell.OpenSettingsSectionCommand.Execute(SettingsSection.AccountSecurity);
                        Settle();

                        DeviceSessionSettingsView card = Assert.Single(view.GetVisualDescendants().OfType<DeviceSessionSettingsView>(), static c => c.IsEffectivelyVisible);
                        DeviceSessionsViewModel devices = shell.Settings.DeviceSessions!;
                        Assert.Same(devices, card.DataContext);
                        Assert.Equal(3, devices.Rows.Count);
                        Assert.Contains(shell.L.SettingsDevicesHeader, Texts(card));
                        Assert.Contains(shell.L.SettingsDevicesKeepNote, Texts(card));
                        Assert.All(devices.Rows, r => Assert.Contains(r.Name, Texts(card)));
                        Assert.All(devices.Rows, r => Assert.Contains(r.SignedInText, Texts(card)));
                        Assert.All(devices.Rows, r => Assert.Contains(r.LastActiveText, Texts(card)));
                        _ = Assert.Single(Texts(card), t => t == shell.L.SettingsDeviceThis);
                        Assert.Equal(2, Shown(card, "deviceSignOut").Length);
                        Assert.DoesNotContain(shell.L.SettingsDevicesLoading, Texts(card));
                        Assert.DoesNotContain(shell.L.SettingsDevicesLoadFailed, Texts(card));
                        AssertInsideTheWindow(Shown(card, "deviceSignOut")[0], window);

                        // One device: the question, then Cancel, then the sign-out.
                        Press(Shown(card, "deviceSignOut")[0]);
                        Assert.Contains(shell.L.SettingsDeviceConfirm, Texts(card));
                        AssertInsideTheWindow(Shown(card, "deviceConfirm")[0], window);
                        Press(Shown(card, "deviceCancel")[0]);
                        Assert.DoesNotContain(shell.L.SettingsDeviceConfirm, Texts(card));
                        Press(Shown(card, "deviceSignOut")[0]);
                        Press(Assert.Single(Shown(card, "deviceConfirm")));
                        Assert.Equal(2, devices.Rows.Count);
                        _ = Assert.Single(Shown(card, "deviceSignOut"));

                        // All others.
                        Button all = Named(card, "SignOutOtherDevicesButton");
                        AssertInsideTheWindow(all, window);
                        Press(all);
                        Assert.False(all.IsEffectivelyVisible);
                        Assert.Contains(shell.L.SettingsDevicesConfirmOthers, Texts(card));
                        Press(Named(card, "CancelSignOutOtherDevicesButton"));
                        Press(all);
                        Press(Named(card, "ConfirmSignOutOtherDevicesButton"));
                        _ = Assert.Single(devices.Rows);
                        Assert.Empty(Shown(card, "deviceSignOut"));
                        Assert.False(all.IsEffectivelyVisible);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task LoadingFailureRetryBusyAndARefusedSignOut_AreShown()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                DesktopAccount account = new("scope-first", Guid.CreateVersion7());
                TaskCompletionSource<(OpStatus, IReadOnlyList<DeviceSessionItem>)> list = new();
                TaskCompletionSource<OpStatus> revoke = new();
                DeviceSessionItem here = new(Guid.CreateVersion7(), "Máy tính", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, true);
                DeviceSessionItem away = new(Guid.CreateVersion7(), "Điện thoại", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, false);
                _ = account.Session.DeviceSessions.ListOwnDeviceSessionsAsync(Arg.Any<CancellationToken>())
                    .Returns(list.Task, Task.FromResult<(OpStatus, IReadOnlyList<DeviceSessionItem>)>((OpStatus.Ok, [here, away])));
                _ = account.Session.DeviceSessions.RevokeOwnDeviceSessionAsync(away.DeviceSessionId, Arg.Any<CancellationToken>()).Returns(revoke.Task);
                AppShellView view = new();
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    await shell.AttachSessionAsync(account.Session).ConfigureAwait(true);
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window { Width = 1200, Height = 800, Content = view });
                    window.Show();
                    try
                    {
                        shell.OpenSettingsSectionCommand.Execute(SettingsSection.AccountSecurity);
                        Settle();
                        DeviceSessionSettingsView card = Assert.Single(view.GetVisualDescendants().OfType<DeviceSessionSettingsView>(), static c => c.IsEffectivelyVisible);
                        Assert.Contains(shell.L.SettingsDevicesLoading, Texts(card));
                        Assert.DoesNotContain(shell.L.SettingsDevicesLoadFailed, Texts(card));

                        list.SetResult((OpStatus.Unavailable, []));
                        Settle();
                        Assert.DoesNotContain(shell.L.SettingsDevicesLoading, Texts(card));
                        Assert.Contains(shell.L.SettingsDevicesLoadFailed, Texts(card));

                        Press(Named(card, "DeviceSessionsRetryButton"));
                        Assert.DoesNotContain(shell.L.SettingsDevicesLoadFailed, Texts(card));
                        Button signOut = Assert.Single(Shown(card, "deviceSignOut"));
                        Press(signOut);
                        Press(Assert.Single(Shown(card, "deviceConfirm")));
                        Assert.False(signOut.IsEffectivelyEnabled);
                        Assert.False(Named(card, "SignOutOtherDevicesButton").IsEffectivelyEnabled);
                        Assert.DoesNotContain(shell.L.SettingsDeviceSignOutFailed, Texts(card));

                        revoke.SetResult(OpStatus.Unavailable);
                        Settle();
                        Assert.True(signOut.IsEffectivelyEnabled);
                        Assert.True(Named(card, "SignOutOtherDevicesButton").IsEffectivelyEnabled);
                        Assert.Contains(shell.L.SettingsDeviceSignOutFailed, Texts(card));
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static string?[] Texts(Control root)
        => [.. root.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible).Select(static t => t.Text)];

    private static Button[] Shown(Control root, string className)
        => [.. root.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains(className) && b.IsEffectivelyVisible)];

    private static Button Named(Control root, string name)
        => Assert.Single(root.GetVisualDescendants().OfType<Button>(), b => b.Name == name);

    private static void Press(Button button)
    {
        Assert.True(button.IsEffectivelyVisible);
        Assert.True(button.IsEffectivelyEnabled);
        Assert.NotNull(button.Command);
        button.Command.Execute(button.CommandParameter);
        Settle();
    }

    private static void AssertInsideTheWindow(Control control, Window window)
    {
        Point right = Assert.NotNull(control.TranslatePoint(new Point(control.Bounds.Width, 0), window));
        Assert.InRange(right.X, 1, window.Bounds.Width);
        Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0);
    }

    private static void Settle() => Avalonia.Threading.Dispatcher.UIThread.RunJobs();
}
