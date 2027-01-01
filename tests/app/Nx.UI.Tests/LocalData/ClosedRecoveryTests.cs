// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Shell.Platform.Vault;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.ScopeKeys;
using Nx.UI.Tests.Fixtures.Disk;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.LocalData;

/// <summary>
/// A fault that can pass keeps a closed account until it gets through; a sign-out on the closed screen takes the stored
/// sign-in whatever state the account is in; the screen the member opened stays.
/// </summary>
[Collection("Headless")]
public sealed class ClosedRecoveryTests : IDisposable
{
    private readonly ClosedDataHarness _app = new();

    public void Dispose() => _app.Dispose();

    [SingleThreadFact]
    public async Task ASocketThatCannotBeMadeAtTheStart_KeepsTheAccountOnTheRail_AndItOpensWithoutARestart()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        _app.FactoryFaults = 1;
        AppShellViewModel shell = _app.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.False(shell.IsShowingChooseServer);
            Assert.Equal("acme", shell.ClosedAccount!.OrganizationName);
            Assert.True(shell.ClosedAccount.NeedsConnection);
            _ = Assert.Single(shell.Servers);

            await _app.UntilAsync(() => shell.ActiveWorkspace is not null, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            Assert.Equal("bản nháp", (await shell.ActiveWorkspace!.Session.LoadDraftsAsync().ConfigureAwait(true))[ClosedDataHarness.Room].Text);
        }
    }

    [SingleThreadFact]
    public async Task ASessionFileThatCannotBeReadAtAClose_KeepsTheAccountClosed_UntilItCanBe()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        AppShellViewModel shell = await this.OpenShellAsync().ConfigureAwait(true);
        await using (shell.ConfigureAwait(true))
        {
            FileStream locked = new(_app.VaultPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            await using (locked.ConfigureAwait(true))
            {
                await this.CloseAsync(shell).ConfigureAwait(true);
                _app.IsOnline = true;
                int sessions = _app.SessionsMade;
                for (int i = 0; i < 20; i++)
                {
                    _app.Time.Advance(TimeSpan.FromSeconds(10));
                    await Task.Delay(20).ConfigureAwait(true);
                }

                await _app.SettleAsync().ConfigureAwait(true);

                Assert.Equal(sessions, _app.SessionsMade);
                Assert.False(shell.IsShowingChooseServer);
                Assert.True(shell.ClosedAccount!.NeedsConnection);
                _ = Assert.Single(shell.Servers);
            }

            await _app.UntilAsync(() => shell.ActiveWorkspace is not null, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
        }
    }

    // No session object: the socket cannot be made, now or for the sign-out.
    [SingleThreadFact]
    public async Task SignOutWithNoSessionAndNoServer_TakesTheStoredSignInFromTheDevice()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        _app.FactoryFaults = int.MaxValue;
        AppShellViewModel shell = _app.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            await shell.ClosedAccount!.SignOutCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Null(shell.ClosedAccount);
            Assert.Empty(shell.Servers);
            Assert.True(shell.IsShowingChooseServer);
            Assert.Empty(await new FileSessionTokenVault(_app.VaultPath).ReadAllAsync().ConfigureAwait(true));
        }
    }

    [SingleThreadFact]
    public async Task SignOutWithNoSession_AlsoSignsOutOnTheServer()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        _app.FactoryFaults = 1;
        AppShellViewModel shell = _app.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            _app.Socket.DeviceSessions.ClearReceivedCalls();

            Task signOut = shell.ClosedAccount!.SignOutCommand.ExecuteAsync(null);
            await _app.UntilAsync(() => signOut.IsCompleted, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            await signOut.ConfigureAwait(true);

            _ = _app.Socket.DeviceSessions.Received(1).SignOutSessionAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>());
            Assert.Empty(await new FileSessionTokenVault(_app.VaultPath).ReadAllAsync().ConfigureAwait(true));
        }
    }

    [SingleThreadFact]
    public async Task TheScreenTheMemberOpened_StaysOverAnAccountThatClosesAndOpens()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        AppShellViewModel shell = await this.OpenShellAsync().ConfigureAwait(true);
        await using (shell.ConfigureAwait(true))
        {
            shell.ShowAddServerCommand.Execute(null);
            shell.ChooseServer.ServerUrlInput = "chat.example.tes";

            await this.CloseAsync(shell).ConfigureAwait(true);

            Assert.True(shell.IsShowingChooseServer);
            Assert.Equal("chat.example.tes", shell.ChooseServer.ServerUrlInput);

            _app.IsOnline = true;
            await _app.UntilAsync(() => shell.ActiveWorkspace is not null, TimeSpan.FromSeconds(1)).ConfigureAwait(true);

            Assert.True(shell.IsShowingChooseServer);
            Assert.Equal("chat.example.tes", shell.ChooseServer.ServerUrlInput);

            shell.ChooseServer.CancelCommand.Execute(null);
            Assert.False(shell.IsShowingChooseServer);
            Assert.True(shell.IsShowingWorkspace);
        }
    }

    [SingleThreadFact]
    public async Task LeavingTheScreenTheMemberOpened_ShowsTheClosedOne()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        AppShellViewModel shell = await this.OpenShellAsync().ConfigureAwait(true);
        await using (shell.ConfigureAwait(true))
        {
            shell.ShowAddServerCommand.Execute(null);
            await this.CloseAsync(shell).ConfigureAwait(true);

            shell.ChooseServer.CancelCommand.Execute(null);

            Assert.False(shell.IsShowingChooseServer);
            Assert.True(shell.IsShowingClosedData);
        }
    }

    // The purge of an account that lost its customer rooms runs before there is a store to purge.
    [SingleThreadFact]
    public async Task WhatTheMemberMayNoLongerRead_IsRemovedOnceTheStoreIsOpen()
    {
        string scopeKey = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        Guid customer = Guid.CreateVersion7();
        await this.WithStoreAsync(scopeKey, store => store.UpsertRoomAsync(new ConversationRoomItem
        {
            RoomId = customer,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            Title = "khách",
        })).ConfigureAwait(true);
        AppShellViewModel shell = await this.OpenShellAsync().ConfigureAwait(true);
        await using (shell.ConfigureAwait(true))
        {
            await _app.UntilAsync(() => shell.ActiveWorkspace!.Session is { } session
                && ((Nx.Shell.Services.Session.SocketWorkspaceSession)session).CustomerPurge.IsCompleted).ConfigureAwait(true);
        }

        await this.WithStoreAsync(scopeKey, async store => Assert.DoesNotContain(
            await store.LoadRoomsAsync().ConfigureAwait(true),
            room => room.RoomId == customer)).ConfigureAwait(true);
    }

    private async Task WithStoreAsync(string scopeKey, Func<SqliteLocalWorkspaceStore, Task> use)
    {
        FileScopeKeyStore keys = _app.Keys();
        using IDisposable lease = keys.Unlock(scopeKey, LocalDataKey.Share);
        byte[] key = await keys.GetOrCreateDatabaseKeyAsync(scopeKey).ConfigureAwait(true);
        SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore
            .OpenAsync(scopeKey, keys.GetWorkspaceDatabasePath(scopeKey), databaseKey: key)
            .ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await use(store).ConfigureAwait(true);
        }
    }

    private async Task<AppShellViewModel> OpenShellAsync()
    {
        AppShellViewModel shell = _app.Shell();
        await shell.RestoreLastSessionAsync().ConfigureAwait(true);
        await _app.UntilAsync(() => shell.ActiveWorkspace is not null, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
        return shell;
    }

    private async Task CloseAsync(AppShellViewModel shell)
    {
        _app.IsOnline = false;
        _app.Time.Advance(AppShellViewModel.OfflineCloseAfter + TimeSpan.FromSeconds(1));
        await _app.UntilAsync(() => shell.ActiveWorkspace is null).ConfigureAwait(true);
    }
}
