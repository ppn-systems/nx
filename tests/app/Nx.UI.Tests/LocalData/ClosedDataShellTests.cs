// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.LocalData;

/// <summary>What the app shows of the data on the device, with and without the server.</summary>
[Collection("Headless")]
public sealed class ClosedDataShellTests : IDisposable
{
    private readonly ClosedDataHarness _app = new();

    public void Dispose() => _app.Dispose();

    [SingleThreadFact]
    public async Task StartWithoutANetwork_ShowsNothingOfTheStore_AndOpensWhenTheServerComesBack()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        _app.IsOnline = false;
        AppShellViewModel shell = _app.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.Null(shell.ActiveWorkspace);
            Assert.True(shell.IsShowingClosedData);
            Assert.False(shell.IsShowingChooseServer);
            Assert.Equal("acme", shell.ClosedAccount!.OrganizationName);
            Assert.False(shell.ClosedAccount.NeedsConnection);

            await _app.UntilAsync(() => shell.ClosedAccount!.NeedsConnection, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            Assert.Null(shell.ActiveWorkspace);

            _app.IsOnline = true;
            await _app.UntilAsync(() => shell.ActiveWorkspace is not null, TimeSpan.FromSeconds(1)).ConfigureAwait(true);

            Assert.Null(shell.ClosedAccount);
            Assert.True(shell.IsShowingWorkspace);
            Assert.Equal("bản nháp", (await shell.ActiveWorkspace!.Session.LoadDraftsAsync().ConfigureAwait(true))[ClosedDataHarness.Room].Text);
        }
    }

    [SingleThreadFact]
    public async Task StartWithALockedAccount_ShowsNothing_AndEndsTheAccount()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        _ = _app.Locked.Add("acme");
        int asked = _app.ShareRequests;
        AppShellViewModel shell = _app.Shell();
        await using (shell.ConfigureAwait(true))
        {
            bool workspaceSeen = false;
            shell.PropertyChanged += (_, _) => workspaceSeen |= shell.ActiveWorkspace is not null;

            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await _app.UntilAsync(() => shell.IsShowingChooseServer, TimeSpan.FromSeconds(1)).ConfigureAwait(true);

            Assert.False(workspaceSeen);
            Assert.Null(shell.ClosedAccount);
            Assert.Equal(asked, _app.ShareRequests);
        }
    }

    [SingleThreadFact]
    public async Task WithoutAConnection_TheDataClosesAtFifteenMinutes_AndNotBefore()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        AppShellViewModel shell = await this.OpenShellAsync().ConfigureAwait(true);
        await using (shell.ConfigureAwait(true))
        {
            shell.ActiveWorkspace!.MessageTimeline.PhotoViewer.IsOpen = true;
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            shell.OpenSettingsSectionCommand.Execute(SettingsSection.General);
            _app.Time.Advance(TimeSpan.FromSeconds(1));
            _app.IsOnline = false;

            _app.Time.Advance(AppShellViewModel.OfflineCloseAfter - TimeSpan.FromSeconds(1));
            Assert.Same(workspace, shell.ActiveWorkspace);

            _app.Time.Advance(TimeSpan.FromSeconds(1));
            Assert.Null(shell.ActiveWorkspace);
            Assert.True(shell.IsShowingClosedData);
            Assert.True(shell.ClosedAccount!.NeedsConnection);
            Assert.False(shell.Settings.IsOpen);
            Assert.False(workspace.MessageTimeline.PhotoViewer.IsOpen);

            _app.IsOnline = true;
            await _app.UntilAsync(() => shell.ActiveWorkspace is not null, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            Assert.NotSame(workspace, shell.ActiveWorkspace);
            Assert.Equal("bản nháp", (await shell.ActiveWorkspace!.Session.LoadDraftsAsync().ConfigureAwait(true))[ClosedDataHarness.Room].Text);
        }
    }

    [SingleThreadFact]
    public async Task AConnectionThatStays_NeverCloses()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        AppShellViewModel shell = await this.OpenShellAsync().ConfigureAwait(true);
        await using (shell.ConfigureAwait(true))
        {
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;

            for (int i = 0; i < 3 * 90; i++)
            {
                _app.Time.Advance(TimeSpan.FromSeconds(10));
                await Task.Yield();
            }

            Assert.Same(workspace, shell.ActiveWorkspace);
        }
    }

    // The clock of the app stands still while a phone sleeps; the time since boot and the date do not.
    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BackFromSleep_TheDataIsClosedBeforeAnythingIsShown(bool dateSetBack)
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        AppShellViewModel shell = await this.OpenShellAsync().ConfigureAwait(true);
        await using (shell.ConfigureAwait(true))
        {
            shell.SetAppInFront(false);
            _app.IsOnline = false;
            if (dateSetBack)
            {
                _app.Time.AdjustTime(_app.Time.GetUtcNow() - TimeSpan.FromDays(1));
            }

            _app.SinceBoot += AppShellViewModel.OfflineCloseAfter;

            // Before any timer has run.
            shell.SetAppInFront(true);

            Assert.Null(shell.ActiveWorkspace);
            Assert.True(shell.IsShowingClosedData);
        }
    }

    [SingleThreadFact]
    public async Task ADateMovedOn_ClosesTheData_WhenNothingElseCounted()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        AppShellViewModel shell = await this.OpenShellAsync().ConfigureAwait(true);
        await using (shell.ConfigureAwait(true))
        {
            shell.SetAppInFront(false);
            _app.IsOnline = false;
            _app.Time.AdjustTime(_app.Time.GetUtcNow() + AppShellViewModel.OfflineCloseAfter);

            shell.SetAppInFront(true);

            Assert.Null(shell.ActiveWorkspace);
        }
    }

    [SingleThreadFact]
    public async Task SeveralAccounts_OneLocked_OnlyThatOneEnds()
    {
        _ = await _app.SignInAndLeaveDraftAsync("beta", "b").ConfigureAwait(true);
        _ = await _app.SignInAndLeaveDraftAsync("acme", "a").ConfigureAwait(true);
        _ = _app.Locked.Add("beta");
        AppShellViewModel shell = _app.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await _app.UntilAsync(() => shell.ActiveWorkspace is not null && shell.Servers.Count == 1, TimeSpan.FromSeconds(1)).ConfigureAwait(true);

            Assert.Equal("acme", shell.ActiveWorkspace!.Account.OrganizationName);
        }
    }

    [SingleThreadFact]
    public async Task SeveralAccountsWithoutANetwork_AreOnTheRailByOrganizationOnly_AndSignOutLeavesTheOther()
    {
        _ = await _app.SignInAndLeaveDraftAsync("beta", "b").ConfigureAwait(true);
        _ = await _app.SignInAndLeaveDraftAsync("acme", "a").ConfigureAwait(true);
        _app.IsOnline = false;
        AppShellViewModel shell = _app.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.Equal(["acme", "beta"], shell.Servers.Select(s => s.OrganizationName).Order(StringComparer.Ordinal));
            Assert.All(shell.Servers, s => Assert.Null(s.Workspace));
            Assert.All(shell.Servers, s => Assert.Equal(0, s.BadgeCount));

            string shown = shell.ClosedAccount!.ScopeKey;
            shell.Servers.Single(s => s.ScopeKey != shown).SelectCommand.Execute(null);
            string other = shell.ClosedAccount!.ScopeKey;
            Assert.NotEqual(shown, other);

            await shell.ClosedAccount.SignOutCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(shown, shell.ClosedAccount!.ScopeKey);
            _ = Assert.Single(shell.Servers);
        }
    }

    private async Task<AppShellViewModel> OpenShellAsync()
    {
        AppShellViewModel shell = _app.Shell();
        await shell.RestoreLastSessionAsync().ConfigureAwait(true);
        await _app.UntilAsync(() => shell.ActiveWorkspace is not null, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
        return shell;
    }
}
