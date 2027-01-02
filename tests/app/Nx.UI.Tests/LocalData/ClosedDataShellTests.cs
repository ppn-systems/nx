// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Shell.Platform;
using Nx.Socket.Chat.Rooms;
using Nx.UI.Components.Views.Onboarding;
using Nx.UI.Components.Views.Rooms;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Components.Views.Workspace;
using Nx.UI.Components.Windows;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Disk;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell.Notifications;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.SharedMedia;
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
            await _app.AdvanceAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            _app.IsOnline = false;

            await _app.AdvanceAsync(AppShellViewModel.OfflineCloseAfter - TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            Assert.Same(workspace, shell.ActiveWorkspace);

            await _app.AdvanceAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            Assert.Null(shell.ActiveWorkspace);
            Assert.True(shell.IsShowingClosedData);
            Assert.True(shell.ClosedAccount!.NeedsConnection);
            Assert.False(shell.Settings.IsOpen);

            _app.IsOnline = true;
            await _app.UntilAsync(() => shell.ActiveWorkspace is not null, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            Assert.NotSame(workspace, shell.ActiveWorkspace);
            Assert.Equal("bản nháp", (await shell.ActiveWorkspace!.Session.LoadDraftsAsync().ConfigureAwait(true))[ClosedDataHarness.Room].Text);
        }
    }

    // A read that waits for the next connection ends with the disposal of its socket session (RepeatedReadWebSocketTests,
    // DisposeWhileTheReadWaits). Closing the account is the lock that has to get there.
    [SingleThreadFact]
    public async Task WithoutAConnection_ClosingTheData_DisposesTheSocketSession_AndNotBefore()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        AppShellViewModel shell = await this.OpenShellAsync().ConfigureAwait(true);
        await using (shell.ConfigureAwait(true))
        {
            await _app.AdvanceAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            _app.IsOnline = false;
            _app.Socket.ClearReceivedCalls();

            await _app.AdvanceAsync(AppShellViewModel.OfflineCloseAfter - TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            await _app.Socket.DidNotReceive().DisposeAsync().ConfigureAwait(true);

            // The session goes after the writes of the store, on other threads: waited for, not looked at once.
            await _app.AdvanceAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            await _app.UntilAsync(() => _app.Socket.ReceivedCalls().Any(static call => call.GetMethodInfo().Name == nameof(IAsyncDisposable.DisposeAsync)))
                .ConfigureAwait(true);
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

                // The session's own loops run on other threads and need real time to keep up with the fake one.
                await Task.Delay(2).ConfigureAwait(true);
            }

            await _app.SettleAsync().ConfigureAwait(true);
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
                _app.Time.DateChange = -TimeSpan.FromDays(1);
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
            _app.Time.DateChange = AppShellViewModel.OfflineCloseAfter;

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

    [SingleThreadFact]
    public async Task WhatWasTypedAndNotSent_SurvivesAClose_AndTheAppGoesBackToItsConversation()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        AppShellViewModel shell = await this.OpenShellAsync().ConfigureAwait(true);
        await using (shell.ConfigureAwait(true))
        {
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            await workspace.SelectRoomAsync(ClosedDataHarness.OtherRoom).ConfigureAwait(true);
            workspace.MessageComposer.ComposerText = "gõ dở";
            KeptMessage kept = Kept(ClosedDataHarness.OtherRoom);
            await workspace.Session.SaveKeptMessageAsync(kept).ConfigureAwait(true);

            await this.CloseAsync(shell).ConfigureAwait(true);
            _app.IsOnline = true;
            await _app.UntilAsync(() => shell.ActiveWorkspace?.Room.ActiveRoomId == ClosedDataHarness.OtherRoom, TimeSpan.FromSeconds(1)).ConfigureAwait(true);

            IWorkspaceSession session = shell.ActiveWorkspace!.Session;
            Assert.Equal("gõ dở", (await session.LoadDraftsAsync().ConfigureAwait(true))[ClosedDataHarness.OtherRoom].Text);
            Assert.Equal("gõ dở", shell.ActiveWorkspace.MessageComposer.ComposerText);
            Assert.Equal(kept.Message.ClientMessageId, Assert.Single(await session.LoadKeptMessagesAsync().ConfigureAwait(true)).Message.ClientMessageId);
        }
    }

    [SingleThreadFact]
    public async Task TheAppGoesBackToTheConversationLeft_BeforeTheServersListsAnswer()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        AppShellViewModel shell = await this.OpenShellAsync().ConfigureAwait(true);
        await using (shell.ConfigureAwait(true))
        {
            await shell.ActiveWorkspace!.SelectRoomAsync(ClosedDataHarness.OtherRoom).ConfigureAwait(true);
            await this.CloseAsync(shell).ConfigureAwait(true);

            TaskCompletionSource<SyncRoomsOutcome> held = new();
            _ = _app.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(held.Task);
            _app.IsOnline = true;

            await _app.UntilAsync(() => shell.ActiveWorkspace?.Room.ActiveRoomId == ClosedDataHarness.OtherRoom, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            _ = held.TrySetCanceled();
        }
    }

    [SingleThreadFact]
    public async Task ARoomChosenAsSoonAsTheWorkspaceShows_IsNotReplacedByTheOneLeft()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        AppShellViewModel shell = await this.OpenShellAsync().ConfigureAwait(true);
        await using (shell.ConfigureAwait(true))
        {
            await shell.ActiveWorkspace!.SelectRoomAsync(ClosedDataHarness.OtherRoom).ConfigureAwait(true);
            await this.CloseAsync(shell).ConfigureAwait(true);

            Task? chosen = null;
            shell.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(AppShellViewModel.ActiveWorkspace) || chosen is not null || shell.ActiveWorkspace is not { } workspace)
                {
                    return;
                }

                TaskCompletionSource<Task> selection = new();
                chosen = selection.Task.Unwrap();
                SynchronizationContext own = SynchronizationContext.Current!;
                own.Post(_ => selection.SetResult(workspace.SelectRoomAsync(ClosedDataHarness.Room)), null);

                // As the app's dispatcher, which has a context of its own for each turn: what follows is queued, behind
                // the member's tap, instead of running at once.
                SynchronizationContext.SetSynchronizationContext(new NextTurn(own));
            };
            _app.IsOnline = true;

            await _app.UntilAsync(() => chosen is { IsCompleted: true }, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            await _app.AdvanceAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(true);

            Assert.Equal(ClosedDataHarness.Room, shell.ActiveWorkspace!.Room.ActiveRoomId);
        }
    }

    private sealed class NextTurn(SynchronizationContext own) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => own.Post(d, state);
    }

    [SingleThreadFact]
    public async Task ATappedNotification_WaitsForTheData()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        _app.IsOnline = false;
        AppShellViewModel shell = _app.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            int sessions = _app.SessionsMade;
            await shell.OpenPushTargetAsync(new RoomPushTarget(ClosedDataHarness.Organization("acme"), ClosedDataHarness.OtherRoom)).ConfigureAwait(true);
            Assert.Null(shell.ActiveWorkspace);
            Assert.True(shell.IsShowingClosedData);

            // The account that waits is not restored a second time for the tap.
            Assert.Equal(sessions, _app.SessionsMade);

            _app.IsOnline = true;
            await _app.UntilAsync(() => shell.ActiveWorkspace?.Room.ActiveRoomId == ClosedDataHarness.OtherRoom, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task AValueRefusedForTheMembersOwnState_EndsTheAccount_AndMovesNoFile()
    {
        string scopeKey = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        _app.ShareRefusal = OpStatus.Forbidden;
        Dictionary<string, byte[]> before = _app.DataFiles(scopeKey);
        AppShellViewModel shell = _app.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await _app.UntilAsync(() => shell.IsShowingChooseServer, TimeSpan.FromSeconds(1)).ConfigureAwait(true);

            Assert.Null(shell.ActiveWorkspace);
            Assert.Equal(before, _app.DataFiles(scopeKey));
        }
    }

    [SingleThreadFact]
    public async Task ARefusalThatPasses_IsAskedAgain()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        _app.ShareRefusal = OpStatus.RateLimited;
        AppShellViewModel shell = _app.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            int asked = _app.ShareRequests;
            await _app.UntilAsync(() => _app.ShareRequests > asked, TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.True(shell.IsShowingClosedData);

            _app.ShareRefusal = null;
            await _app.UntilAsync(() => shell.ActiveWorkspace is not null, TimeSpan.FromSeconds(5)).ConfigureAwait(true);
        }
    }

    // Through a sign-in, an open, a close and a second open.
    [SingleThreadFact]
    public async Task NoFileUnderTheDataDirectory_HoldsTheValueOrTheDataKey()
    {
        string scopeKey = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        byte[] dataKey = await _app.DataKeyAsync(scopeKey).ConfigureAwait(true);
        AppShellViewModel shell = await this.OpenShellAsync().ConfigureAwait(true);
        await using (shell.ConfigureAwait(true))
        {
            await this.CloseAsync(shell).ConfigureAwait(true);
            _app.IsOnline = true;
            await _app.UntilAsync(() => shell.ActiveWorkspace is not null, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
        }

        string[] files = Directory.GetFiles(_app.Root, "*", SearchOption.AllDirectories);
        Assert.Contains(files, static f => f.EndsWith(Path.Combine("store-1", "db.vault"), StringComparison.Ordinal));
        foreach (byte[] secret in new[] { dataKey, LocalDataKey.Share })
        {
            foreach (byte[] form in new[] { secret, Encoding.ASCII.GetBytes(Convert.ToHexString(secret)), Encoding.ASCII.GetBytes(Convert.ToHexStringLower(secret)), Encoding.ASCII.GetBytes(Convert.ToBase64String(secret)) })
            {
                Assert.All(files, file => Assert.Equal(-1, ReadShared(file).AsSpan().IndexOf(form)));
            }
        }
    }

    // The screen itself: the workspace and its viewer window go, and the closed screen says which organization it is.
    [Fact]
    public async Task TheClosedScreen_TakesTheWindowFromTheWorkspaceAndItsViewer()
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
                // What a timer posts from the pool must reach the screen's thread.
                AppShellViewModel shell = _app.Shell(new UIDispatcher());
                await using (shell.ConfigureAwait(true))
                {
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = 1280, Height = 800, Content = view });
                    window.Show();
                    try
                    {
                        // The server's list stays out: read behind the workspace, it would take the made-up picture below
                        // from the viewer, at a moment the test does not choose.
                        _ = _app.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new TaskCompletionSource<SyncRoomsOutcome>().Task);
                        await shell.RestoreLastSessionAsync().ConfigureAwait(true);
                        await _app.UntilAsync(() => shell.ActiveWorkspace is not null, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();
                        Assert.True(view.GetVisualDescendants().OfType<WorkspaceView>().Single().IsVisible);
                        Assert.False(view.GetVisualDescendants().OfType<ClosedAccountView>().Single().IsVisible);
                        PhotoViewerViewModel viewer = shell.ActiveWorkspace!.MessageTimeline.PhotoViewer;
                        viewer.UseExternalWindow = true;
                        Guid messageId = Guid.CreateVersion7();
                        viewer.Open("phòng", [new PhotoFilmstripItemViewModel(messageId, Guid.Empty, "a.png", "Anna", "A", 0, "d", "d", "t", null, 0, false, static _ => { })], messageId);
                        Dispatcher.UIThread.RunJobs();
                        _ = Assert.Single(window.OwnedWindows.OfType<PhotoViewerWindow>());
                        DangerConfirmViewModel confirmation = shell.ActiveWorkspace.Room.RoomActions.Confirmation;
                        confirmation.IsOpen = true;
                        Dispatcher.UIThread.RunJobs();
                        DangerConfirmDialogView asked = view.GetVisualDescendants().OfType<DangerConfirmDialogView>().Single();
                        Assert.True(asked.IsEffectivelyVisible);

                        await this.CloseAsync(shell).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();

                        Assert.Empty(window.OwnedWindows.OfType<PhotoViewerWindow>());
                        Assert.False(asked.IsEffectivelyVisible);

                        // The question is given up when the workspace is disposed, after the drafts are written.
                        await _app.UntilAsync(() => !confirmation.IsOpen).ConfigureAwait(true);
                        ClosedAccountView closed = view.GetVisualDescendants().OfType<ClosedAccountView>().Single();
                        Assert.True(closed.IsVisible);
                        Assert.False(view.GetVisualDescendants().OfType<WorkspaceView>().Single().IsVisible);
                        List<string?> texts = [.. closed.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible).Select(static t => t.Text)];
                        Assert.Contains("acme", texts);
                        Assert.Contains(shell.ClosedAccount!.Title, texts);
                        Assert.Contains(shell.ClosedAccount.Message, texts);
                        Assert.DoesNotContain(texts, static t => t is "bản nháp" or "Tôi");
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private async Task CloseAsync(AppShellViewModel shell)
    {
        await _app.AdvanceAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(true);
        _app.IsOnline = false;
        _app.Time.Advance(AppShellViewModel.OfflineCloseAfter);
        await _app.UntilAsync(() => shell.ActiveWorkspace is null && shell.IsShowingClosedData).ConfigureAwait(true);
    }

    // A database that is still open can be read, on Windows too.
    private static byte[] ReadShared(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using MemoryStream copy = new();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static KeptMessage Kept(Guid room)
    {
        Guid clientMessageId = Guid.CreateVersion7();
        ChatMessageItem row = new()
        {
            MessageId = clientMessageId,
            ClientMessageId = clientMessageId,
            RoomId = room,
            RoomSeq = 0,
            SenderId = Guid.CreateVersion7(),
            SenderName = "Tôi",
            CreatedAtUtc = DateTimeOffset.UnixEpoch,
            Body = "chưa gửi được",
            DeliveryState = MessageDeliveryState.NotConfirmed,
            IsKept = true,
        };
        return new KeptMessage(new OutgoingMessage(room, clientMessageId, "chưa gửi được"), row, 1);
    }

    private async Task<AppShellViewModel> OpenShellAsync()
    {
        AppShellViewModel shell = _app.Shell();
        await shell.RestoreLastSessionAsync().ConfigureAwait(true);
        await _app.UntilAsync(() => shell.ActiveWorkspace is not null, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
        return shell;
    }
}
