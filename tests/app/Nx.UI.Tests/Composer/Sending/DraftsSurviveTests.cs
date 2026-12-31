// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Disk;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Composer.Sending;

/// <summary>What is typed in the open room is stored at every moment the app may be lost, and put back from there.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The shell and the workspace dispose their sessions.")]
public sealed class DraftsSurviveTests
{
    private const string Typed = "đang viết dở";
    private static readonly QuoteReplyPreview s_quote = new(Guid.Parse("01930000-0000-7000-8000-00000000d001"), "Lan", "câu hỏi");

    /// <summary>What happens after the member typed.</summary>
    public enum Moment
    {
        AppOutOfView,
        BackToTheList,
        AnotherSection,
        APause,
        SignOut,
        SessionEndedByServer,
        TheShellEnds,
    }

    [SingleThreadTheory]
    [InlineData(Moment.AppOutOfView)]
    [InlineData(Moment.BackToTheList)]
    [InlineData(Moment.AnotherSection)]
    [InlineData(Moment.APause)]
    [InlineData(Moment.SignOut)]
    [InlineData(Moment.SessionEndedByServer)]
    [InlineData(Moment.TheShellEnds)]
    public async Task WhatWasTyped_ComesBack(Moment moment)
    {
        using DraftDisk disk = await DraftDisk.OpenAsync().ConfigureAwait(true);
        await using (disk.Store.ConfigureAwait(true))
        {
            DesktopAccount account = NewAccount(disk);
            ConversationRoomItem room = account.AddRoom("Khách", customer: true);
            await TypeThenAsync(account, room, moment, Typed, s_quote, ComposerMode.InternalNote).ConfigureAwait(true);

            await AssertComposerAsync(disk, account, room, Typed, s_quote, ComposerMode.InternalNote).ConfigureAwait(true);
        }
    }

    [SingleThreadTheory]
    [InlineData(Moment.AppOutOfView)]
    [InlineData(Moment.BackToTheList)]
    [InlineData(Moment.AnotherSection)]
    [InlineData(Moment.APause)]
    [InlineData(Moment.SignOut)]
    [InlineData(Moment.SessionEndedByServer)]
    [InlineData(Moment.TheShellEnds)]
    public async Task AnEmptiedComposer_DoesNotBringTheOldDraftBack(Moment moment)
    {
        using DraftDisk disk = await DraftDisk.OpenAsync().ConfigureAwait(true);
        await using (disk.Store.ConfigureAwait(true))
        {
            DesktopAccount account = NewAccount(disk);
            ConversationRoomItem room = account.AddRoom("Khách", customer: true);
            await disk.Store.SaveDraftAsync(room.RoomId, new RoomDraftState("cũ", null, ComposerMode.PublicReply)).ConfigureAwait(true);

            await TypeThenAsync(account, room, moment, string.Empty, null, ComposerMode.PublicReply).ConfigureAwait(true);

            Assert.Empty(await disk.Store.LoadDraftsAsync().ConfigureAwait(true));
            await AssertComposerAsync(disk, account, room, string.Empty, null, ComposerMode.PublicReply).ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task ThePause_IsOneSecondAfterTheLastChange_AndDoesNotRebuildTheList()
    {
        using DraftDisk disk = await DraftDisk.OpenAsync().ConfigureAwait(true);
        await using (disk.Store.ConfigureAwait(true))
        {
            DesktopAccount account = NewAccount(disk);
            ConversationRoomItem room = account.AddRoom("Nhóm");
            FakeTimeProvider time = new();
            WorkspaceViewModel vm = await OpenAsync(account, room, time).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                int rebuilt = 0;
                vm.ConversationList.Refreshed += () => rebuilt++;

                vm.MessageComposer.ComposerText = "một";
                await PassAsync(time, TimeSpan.FromMilliseconds(900)).ConfigureAwait(true);
                vm.MessageComposer.ComposerText = "một hai";
                await PassAsync(time, TimeSpan.FromMilliseconds(900)).ConfigureAwait(true);
                Assert.Empty(await disk.Store.LoadDraftsAsync().ConfigureAwait(true));

                await PassAsync(time, TimeSpan.FromMilliseconds(100)).ConfigureAwait(true);

                Assert.Equal("một hai", (await disk.Store.LoadDraftsAsync().ConfigureAwait(true))[room.RoomId].Text);
                Assert.Equal(0, rebuilt);
            }
        }
    }

    [SingleThreadFact]
    public async Task AChangeOfTheModeOrTheQuoteAlone_IsStoredAfterThePause()
    {
        using DraftDisk disk = await DraftDisk.OpenAsync().ConfigureAwait(true);
        await using (disk.Store.ConfigureAwait(true))
        {
            DesktopAccount account = NewAccount(disk);
            ConversationRoomItem room = account.AddRoom("Khách", customer: true);
            FakeTimeProvider time = new();
            WorkspaceViewModel vm = await OpenAsync(account, room, time).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                async Task<RoomDraftState> StoredAsync()
                {
                    await PassAsync(time, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
                    return (await disk.Store.LoadDraftsAsync().ConfigureAwait(true))[room.RoomId];
                }

                vm.MessageComposer.ComposerText = Typed;
                Assert.Equal(ComposerMode.PublicReply, (await StoredAsync().ConfigureAwait(true)).Mode);

                vm.MessageComposer.ActiveComposerMode = ComposerMode.InternalNote;
                Assert.Equal(ComposerMode.InternalNote, (await StoredAsync().ConfigureAwait(true)).Mode);

                vm.MessageComposer.ActiveQuoteReply = s_quote;
                Assert.Equal(s_quote, (await StoredAsync().ConfigureAwait(true)).QuoteReply);

                vm.MessageComposer.CancelQuoteReplyCommand.Execute(null);
                Assert.Null((await StoredAsync().ConfigureAwait(true)).QuoteReply);
            }
        }
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheWordBeingComposed_IsStored_AndNotWrittenIntoTheBox(bool leavesView)
    {
        using DraftDisk disk = await DraftDisk.OpenAsync().ConfigureAwait(true);
        await using (disk.Store.ConfigureAwait(true))
        {
            DesktopAccount account = NewAccount(disk);
            ConversationRoomItem room = account.AddRoom("Nhóm");
            FakeTimeProvider time = new();
            WorkspaceViewModel vm = await OpenAsync(account, room, time).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                Compose(vm, "chào ", "anh");
                if (leavesView)
                {
                    vm.Navigation.IsInView = false;
                }
                else
                {
                    // Only the composed word changes after the text was stored.
                    await PassAsync(time, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
                    vm.MessageComposer.ComposerPreeditText = "chị";
                    await PassAsync(time, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
                }

                string word = leavesView ? "anh" : "chị";
                Assert.Equal("chào " + word, (await disk.Store.LoadDraftsAsync().ConfigureAwait(true))[room.RoomId].Text);
                Assert.Equal("chào ", vm.MessageComposer.ComposerText);
                Assert.Equal(word, vm.MessageComposer.ComposerPreeditText);
            }
        }
    }

    [SingleThreadFact]
    public async Task AReconnectOrTheSameRoomAgain_DoesNotPutTheComposedWordInTheBoxASecondTime()
    {
        using DraftDisk disk = await DraftDisk.OpenAsync().ConfigureAwait(true);
        await using (disk.Store.ConfigureAwait(true))
        {
            DesktopAccount account = NewAccount(disk);
            ConversationRoomItem room = account.AddRoom("Nhóm");
            FakeTimeProvider time = new();
            WorkspaceViewModel vm = await OpenAsync(account, room, time).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                Compose(vm, "chào ", "anh");
                await PassAsync(time, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
                account.Session.ClearReceivedCalls();

                ((ISessionConnectionWorkspaceSession)account.Session).ConnectionStateChanged
                    += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);
                await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);

                _ = await account.Session.Received().LoadRoomsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
                Assert.Equal("chào ", vm.MessageComposer.ComposerText);
                Assert.Equal("anh", vm.MessageComposer.ComposerPreeditText);
                Assert.Equal("chào anh", (await disk.Store.LoadDraftsAsync().ConfigureAwait(true))[room.RoomId].Text);
            }
        }
    }

    [SingleThreadFact]
    public async Task ASentText_IsNeverStored()
    {
        DesktopAccount account = new("0123456789abcdef", Guid.CreateVersion7());
        ConversationRoomItem room = account.AddRoom("Nhóm");
        TaskCompletionSource<ChatMessageItem> answer = new();
        _ = account.Session.SendMessageAsync(default, default, default!, default, default, default!, default, default!, default)
            .ReturnsForAnyArgs(answer.Task);
        List<string> stored = [];
        _ = account.Session.SaveDraftAsync(Arg.Any<Guid>(), Arg.Any<RoomDraftState?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (call.ArgAt<RoomDraftState?>(1) is { } draft)
                {
                    stored.Add(draft.Text);
                }

                return Task.CompletedTask;
            });
        FakeTimeProvider time = new();
        WorkspaceViewModel vm = await OpenAsync(account, room, time).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageComposer.ComposerText = "gửi ngay";
            Task sending = vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);
            await PassAsync(time, TimeSpan.FromSeconds(5)).ConfigureAwait(true);

            Assert.False(sending.IsCompleted);
            Assert.Empty(stored);
        }

        Assert.Empty(stored);
    }

    [SingleThreadFact]
    public async Task AfterTheWorkspaceClosed_NothingIsWritten()
    {
        DesktopAccount account = new("0123456789abcdef", Guid.CreateVersion7());
        ConversationRoomItem room = account.AddRoom("Nhóm");
        FakeTimeProvider time = new();
        WorkspaceViewModel vm = await OpenAsync(account, room, time).ConfigureAwait(true);
        vm.MessageComposer.ComposerText = Typed;
        await vm.DisposeAsync().ConfigureAwait(true);
        account.Session.ClearReceivedCalls();

        vm.MessageComposer.ComposerText = "sau khi đóng";
        vm.Navigation.IsInView = false;
        await PassAsync(time, TimeSpan.FromSeconds(5)).ConfigureAwait(true);

        _ = account.Session.DidNotReceiveWithAnyArgs().SaveDraftAsync(default, default, default);
    }

    [SingleThreadFact]
    public async Task WithDraftsSwitchedOff_NothingIsStored()
    {
        DesktopAccount account = new("0123456789abcdef", Guid.CreateVersion7());
        ConversationRoomItem room = account.AddRoom("Nhóm");
        FakeTimeProvider time = new();
        WorkspaceViewModel vm = await OpenAsync(account, room, time).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.ApplyPreferences(new UserPreferences { AutoRestoreDrafts = false });
            account.Session.ClearReceivedCalls();

            vm.MessageComposer.ComposerText = Typed;
            await PassAsync(time, TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            vm.Navigation.IsInView = false;

            _ = account.Session.DidNotReceiveWithAnyArgs().SaveDraftAsync(default, default, default);
        }
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AToastOfTheOpenRoom_KeepsWhatTheComposerHolds(bool keepsDrafts)
    {
        DesktopAccount account = new("0123456789abcdef", Guid.CreateVersion7());
        ConversationRoomItem room = account.AddRoom("Khách", customer: true);
        AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), new FakeTimeProvider(), startInWorkspace: false);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(account.Session).ConfigureAwait(true);
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            vm.ApplyPreferences(new UserPreferences { AutoRestoreDrafts = keepsDrafts });
            await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
            vm.MessageComposer.ComposerText = Typed;
            vm.MessageComposer.ActiveQuoteReply = s_quote;
            vm.MessageComposer.ActiveComposerMode = ComposerMode.InternalNote;
            _ = vm.MessageComposer.Attachments.PrepareScreenshotAttachment()(ChatAttachmentPreview.Create(Guid.Empty, "man-hinh.png", "image/png", 8, [1, 2, 3, 4], 10, 10), null);
            vm.MessageTimeline.IsAtBottom = false;

            shell.Toast.Show(account.Session.Account.ScopeKey, room.RoomId, "Tiêu đề", string.Empty, playSound: false);
            await shell.Toast.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(Typed, vm.MessageComposer.ComposerText);
            Assert.Equal(s_quote, vm.MessageComposer.ActiveQuoteReply);
            Assert.Equal(ComposerMode.InternalNote, vm.MessageComposer.ActiveComposerMode);
            Assert.True(vm.MessageComposer.Attachments.HasPendingAttachment);
            Assert.True(vm.MessageTimeline.IsAtBottom);
        }
    }

    [SingleThreadFact]
    public async Task AToastOfAnotherRoom_LeavesTheDraftBehindAndShowsThatRoomsOwn()
    {
        DesktopAccount account = new("0123456789abcdef", Guid.CreateVersion7());
        ConversationRoomItem room = account.AddRoom("Một");
        ConversationRoomItem other = account.AddRoom("Hai");
        FakeTimeProvider time = new();
        WorkspaceViewModel vm = await OpenAsync(account, room, time).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageComposer.ComposerText = Typed;

            await vm.SelectRoomAsync(other.RoomId).ConfigureAwait(true);
            Assert.Equal(string.Empty, vm.MessageComposer.ComposerText);
            await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);

            Assert.Equal(Typed, vm.MessageComposer.ComposerText);
        }
    }

    // As the view does while an input method composes a word at the end of the text.
    private static void Compose(WorkspaceViewModel vm, string text, string preedit)
    {
        vm.MessageComposer.ComposerText = text;
        vm.MessageComposer.NotifyComposerCaretMoved(text.Length);
        vm.MessageComposer.ComposerPreeditText = preedit;
    }

    private static DesktopAccount NewAccount(DraftDisk disk)
    {
        DesktopAccount account = new("0123456789abcdef", Guid.Parse("01930000-0000-7000-8000-000000000001"));
        disk.Back(account.Session);
        return account;
    }

    private static async Task<WorkspaceViewModel> OpenAsync(DesktopAccount account, ConversationRoomItem room, TimeProvider time)
    {
        WorkspaceViewModel vm = new(account.Session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
        await vm.InitializeAsync().ConfigureAwait(true);
        await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
        return vm;
    }

    // The timer ends on the clock's thread; what it continues with is queued on this one, ahead of the yields.
    private static async Task PassAsync(FakeTimeProvider time, TimeSpan span)
    {
        time.Advance(span);
        await Task.Yield();
        await Task.Yield();
    }

    // The shell of this run stays open where the moment leaves it open: only what that moment stored is on disk.
    private static async Task TypeThenAsync(
        DesktopAccount account,
        ConversationRoomItem room,
        Moment moment,
        string text,
        QuoteReplyPreview? quote,
        ComposerMode mode)
    {
        FakeTimeProvider time = new();
        AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: false);
        await shell.AttachSessionAsync(account.Session).ConfigureAwait(true);
        if (moment == Moment.BackToTheList)
        {
            shell.SetCompactLayout(true);
        }

        WorkspaceViewModel vm = shell.ActiveWorkspace!;
        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
        vm.MessageComposer.ActiveQuoteReply = quote;
        vm.MessageComposer.ActiveComposerMode = mode;
        vm.MessageComposer.ComposerText = text.Length == 0 ? "xoá đi" : text;
        vm.MessageComposer.ComposerText = text;

        switch (moment)
        {
            case Moment.AppOutOfView:
                shell.SetAppInFront(false);
                break;
            case Moment.BackToTheList:
                vm.BackToConversationListCommand.Execute(null);
                break;
            case Moment.AnotherSection:
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
                break;
            case Moment.APause:
                await PassAsync(time, TimeSpan.FromSeconds(1)).ConfigureAwait(true);
                break;
            case Moment.SignOut:
                // The server does not answer: the draft is on disk before the sign-out is through.
                TaskCompletionSource unanswered = new();
                _ = ((ISessionConnectionWorkspaceSession)account.Session).ForgetTokenAsync(Arg.Any<CancellationToken>()).Returns(unanswered.Task);
                Task signingOut = shell.SignOutActiveScopeCommand.ExecuteAsync(null);
                Assert.False(signingOut.IsCompleted);
                break;
            case Moment.SessionEndedByServer:
                ((ISessionConnectionWorkspaceSession)account.Session).SessionEnded += Raise.Event<Action>();
                break;
            case Moment.TheShellEnds:
                await shell.DisposeAsync().ConfigureAwait(true);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(moment));
        }
    }

    // A new workspace on the same store, as after a restart.
    private static async Task AssertComposerAsync(
        DraftDisk disk,
        DesktopAccount before,
        ConversationRoomItem room,
        string text,
        QuoteReplyPreview? quote,
        ComposerMode mode)
    {
        DesktopAccount after = NewAccount(disk);
        after.Rooms.AddRange(before.Rooms);
        WorkspaceViewModel vm = await OpenAsync(after, room, new FakeTimeProvider()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.Equal(text, vm.MessageComposer.ComposerText);
            Assert.Equal(quote, vm.MessageComposer.ActiveQuoteReply);
            Assert.Equal(mode, vm.MessageComposer.ActiveComposerMode);
        }
    }
}
