// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Settings;

/// <summary>When the real shell asks for the devices, and whose devices the settings show.</summary>
public sealed class DeviceSessionsShellTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero));
    private readonly DesktopAccount _first = new("scope-first", Guid.CreateVersion7());
    private readonly DesktopAccount _second = new("scope-second", Guid.CreateVersion7());

    public DeviceSessionsShellTests()
    {
        Lists(_first);
        Lists(_second);
    }

    [Fact]
    public async Task OnDesktop_TheDevicesAreAskedFor_EachTimeTheAccountSectionComesIntoView()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.OpenSettingsSectionCommand.Execute(SettingsSection.General);
            AssertAsked(_first, 0);

            shell.Settings.SelectSectionCommand.Execute(SettingsSection.AccountSecurity);
            AssertAsked(_first, 1);
            shell.Settings.SelectSectionCommand.Execute(SettingsSection.AccountSecurity);
            AssertAsked(_first, 1);

            // A question left open is gone when the section is shown again.
            OpenBothQuestions(shell);
            shell.Settings.SelectSectionCommand.Execute(SettingsSection.General);
            Assert.DoesNotContain(shell.Settings.DeviceSessions!.Rows, static r => r.IsConfirming);
            shell.Settings.SelectSectionCommand.Execute(SettingsSection.AccountSecurity);
            AssertAsked(_first, 2);

            shell.Settings.CloseCommand.Execute(null);
            shell.Settings.IsOpen = true;
            AssertAsked(_first, 3);
        }
    }

    [Fact]
    public async Task OnAPhone_TheDevicesAreAskedFor_WhenTheSectionPageIsShown_NotOnTheMenu()
    {
        AppShellViewModel shell = this.CreateShell();
        shell.SetCompactLayout(true);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            shell.Settings.ActiveSection = SettingsSection.AccountSecurity;
            shell.OpenMobileSettingsMenuCommand.Execute(null);
            AssertAsked(_first, 0);

            shell.Settings.SelectSectionCommand.Execute(SettingsSection.AccountSecurity);
            AssertAsked(_first, 1);

            shell.Settings.BackToMobileMenuCommand.Execute(null);
            // Turned to the wide layout, the section stands beside the menu.
            shell.SetCompactLayout(false);
            AssertAsked(_first, 2);
        }
    }

    [Fact]
    public async Task AnotherAccount_IsAskedWhileTheSectionIsOpen_AndALateListOfTheFirstStaysWithIt()
    {
        TaskCompletionSource<(OpStatus, IReadOnlyList<DeviceSessionItem>)> late = new();
        _ = _first.Session.DeviceSessions.ListOwnDeviceSessionsAsync(Arg.Any<CancellationToken>()).Returns(late.Task);
        DeviceSessionItem mine = Item("Của tài khoản thứ hai");
        Lists(_second, mine);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            WorkspaceViewModel first = shell.ActiveWorkspace!;
            shell.OpenSettingsSectionCommand.Execute(SettingsSection.AccountSecurity);
            Assert.Same(first.DeviceSessions, shell.Settings.DeviceSessions);

            await shell.AttachSessionAsync(_second.Session).ConfigureAwait(true);
            late.SetResult((OpStatus.Ok, [Item("Của tài khoản thứ nhất")]));

            Assert.Same(shell.ActiveWorkspace!.DeviceSessions, shell.Settings.DeviceSessions);
            Assert.NotSame(first.DeviceSessions, shell.Settings.DeviceSessions);
            Assert.Equal([mine.DeviceSessionId], shell.Settings.DeviceSessions!.Rows.Select(static r => r.Item.DeviceSessionId));
            AssertAsked(_second, 1);
        }
    }

    [Fact]
    public async Task SigningAnAccountOut_EndsItsDevices()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_first.Session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;

            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);
            await workspace.DeviceSessions.LoadAsync().ConfigureAwait(true);

            Assert.Null(shell.Settings.DeviceSessions);
            AssertAsked(_first, 0);
        }
    }

    private static void OpenBothQuestions(AppShellViewModel shell)
    {
        shell.Settings.DeviceSessions!.AskOthersCommand.Execute(null);
        Assert.True(shell.Settings.DeviceSessions.IsConfirmingOthers);
        shell.Settings.DeviceSessions.Rows[0].AskCommand.Execute(null);
        Assert.True(shell.Settings.DeviceSessions.Rows[0].IsConfirming);
    }

    private static DeviceSessionItem Item(string name)
        => new(Guid.CreateVersion7(), name, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, false);

    private static void Lists(DesktopAccount account, params DeviceSessionItem[] items)
        => _ = account.Session.DeviceSessions.ListOwnDeviceSessionsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, IReadOnlyList<DeviceSessionItem>)>((OpStatus.Ok, items.Length == 0 ? [Item("Điện thoại")] : items)));

    private static void AssertAsked(DesktopAccount account, int times)
        => Assert.Equal(times, account.Session.DeviceSessions.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(IDeviceSessionWorkspaceSession.ListOwnDeviceSessionsAsync)));

    private AppShellViewModel CreateShell()
        => FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), _time, startInWorkspace: false);
}
