// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Shell.Services.Rooms;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Rooms;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.Tests.Workspace.Notices;
using Nx.UI.Core.Localization;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.Rooms.Members;
using Nx.UI.ViewModels.Workspace.Rooms.RoomSettings;
using Xunit;
using Nx.UI.ViewModels.Workspace.Profile;

namespace Nx.UI.Tests.Workspace;

/// <summary>A save the server refuses or does not answer: the saved value stays on screen and the member is told.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class SaveFailureTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000f4a1");
    private static readonly Guid s_self = Guid.Parse("01930000-0000-7000-8000-00000000f4b1");

    // Ends a test that hangs, nothing else: a busy run can hold a continuation back for seconds.
    private static readonly TimeSpan s_hangGuard = TimeSpan.FromMinutes(1);

    private static ConversationRoomItem NewRoom() => new()
    {
        RoomId = s_roomId,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PublicChannel,
        Title = "Team",
        MemberPermissions = RoomMemberPermissions.SendMessages,
    };

    private static FakeActiveRoomContext NewContext() => new() { ActiveRoomId = s_roomId, ActiveRoom = NewRoom() };

    private static Task<OpStatus> Answer(bool timesOut)
        => timesOut ? Task.FromException<OpStatus>(new TimeoutException()) : Task.FromResult(OpStatus.Forbidden);

    private static IWorkspaceSession FailingSession(bool timesOut)
    {
        IWorkspaceSession session = TestSessions.Substitute();
        _ = session.RoomManagement.UpdateRoomManagementAsync(Arg.Any<Guid>(), Arg.Any<RoomMemberPermissions>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(_ => Answer(timesOut));
        _ = session.RoomManagement.SetRoomSharingBlockedAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_ => Answer(timesOut));
        _ = session.SetRoomPreferenceAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(_ => Answer(timesOut));
        _ = session.RoomPreferences.SetRoomNotifyLevelAsync(Arg.Any<Guid>(), Arg.Any<NotifyLevel>(), Arg.Any<CancellationToken>()).Returns(_ => Answer(timesOut));
        _ = session.RoomManagement.UpdateRoomProfileAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Answer(timesOut));
        return session;
    }

    private static RoomActionsViewModel Actions(IWorkspaceSession session, List<ConversationRoomItem> applied)
    {
        FakeActiveRoomContext room = NewContext();
        return new(
            session,
            new LocalizationService(),
            new FakeTimeProvider(),
            room,
            room.Find,
            static () => true,
            static () => false,
            static () => false,
            applied.Add,
            static () => { },
            static _ => { },
            static _ => Task.CompletedTask);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PermissionSwitch_ThatIsNotSaved_GoesBackAndIsSentOnce(bool timesOut)
    {
        IWorkspaceSession session = FailingSession(timesOut);
        List<ConversationRoomItem> applied = [];
        FakeActiveRoomContext room = NewContext();
        RoomManagementViewModel vm = new(session.RoomManagement, room, room.Find, static () => true, applied.Add, new LocalizationService());
        vm.Load(NewRoom());

        vm.AllowPinMessages = true;
        await UntilAsync(() => vm.SaveFailed).ConfigureAwait(true);

        Assert.False(vm.AllowPinMessages);
        Assert.True(vm.AllowSendMessages);
        Assert.True(vm.SaveFailed);
        Assert.Empty(applied);
        _ = session.RoomManagement.ReceivedWithAnyArgs(1).UpdateRoomManagementAsync(default, default, default, default, default, default);
    }

    [SingleThreadFact]
    public async Task PermissionSwitch_ChangedTwice_TheFirstFailureDoesNotUndoTheSecond()
    {
        IWorkspaceSession session = TestSessions.Substitute();
        TaskCompletionSource<OpStatus> first = new();
        TaskCompletionSource<OpStatus> second = new();
        TaskCompletionSource secondSent = new();
        _ = session.RoomManagement.UpdateRoomManagementAsync(Arg.Any<Guid>(), Arg.Any<RoomMemberPermissions>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => first.Task,
                _ =>
                {
                    secondSent.SetResult();
                    return second.Task;
                });
        // Continues the test after the save loop has ended, so that the switches are read as they stay.
        TaskCompletionSource<ConversationRoomItem> applied = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeActiveRoomContext room = NewContext();
        RoomManagementViewModel vm = new(session.RoomManagement, room, room.Find, static () => true, updated =>
        {
            // As the host does: the saved room is what Find returns from now on.
            room.ActiveRoom = updated;
            applied.SetResult(updated);
        }, new LocalizationService());
        vm.Load(NewRoom());

        vm.AllowPinMessages = true;
        vm.AllowCreateNotes = true;
        first.SetException(new TimeoutException());
        await secondSent.Task.WaitAsync(s_hangGuard).ConfigureAwait(true);
        Assert.True(vm.AllowPinMessages);
        Assert.True(vm.AllowCreateNotes);
        second.SetResult(OpStatus.Ok);
        ConversationRoomItem saved = await applied.Task.WaitAsync(s_hangGuard).ConfigureAwait(true);

        Assert.True(vm.AllowPinMessages);
        Assert.True(vm.AllowCreateNotes);
        Assert.False(vm.SaveFailed);
        Assert.Equal(
            RoomMemberPermissions.SendMessages | RoomMemberPermissions.PinMessagesAndNotes | RoomMemberPermissions.CreateNotesAndReminders,
            saved.MemberPermissions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BlockSharing_ThatIsNotSaved_ShowsOffAgain(bool timesOut)
    {
        List<ConversationRoomItem> applied = [];
        RoomSharingBlockedViewModel vm = new(FailingSession(timesOut).RoomManagement, new LocalizationService(), NewContext(), static () => true, static () => false, applied.Add);
        List<bool> shown = [];
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.IsBlocked))
            {
                shown.Add(vm.IsBlocked);
            }
        };

        await vm.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal([true, false], shown);
        Assert.True(vm.SaveFailed);
        Assert.Empty(applied);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HideAndPin_ThatAreNotSaved_KeepTheSavedValue(bool timesOut)
    {
        List<ConversationRoomItem> applied = [];
        RoomActionsViewModel vm = Actions(FailingSession(timesOut), applied);

        await vm.ToggleHideCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.False(vm.IsHidden);
        Assert.True(vm.HideSaveFailed);
        Assert.False(vm.PinSaveFailed);

        vm.HideSaveFailed = false;
        await vm.TogglePinCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.False(vm.IsPinned);
        Assert.True(vm.PinSaveFailed);
        Assert.False(vm.HideSaveFailed);
        Assert.Empty(applied);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NotifyLevel_ThatIsNotSaved_KeepsTheDialogOpen(bool timesOut)
    {
        List<ConversationRoomItem> applied = [];
        RoomActionsViewModel actions = Actions(FailingSession(timesOut), applied);
        RoomNotifyLevelViewModel vm = actions.NotifyLevel;
        vm.OpenCommand.Execute(null);
        NotifyLevel saved = vm.SelectedLevel;
        vm.SelectLevelCommand.Execute(NotifyLevel.None);

        await vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.IsOpen);
        Assert.True(vm.SaveFailed);
        Assert.Equal(saved, vm.SelectedLevel);
        Assert.Empty(applied);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Disappearing_ThatIsNotSaved_KeepsTheDialogOpen(bool timesOut)
    {
        List<ConversationRoomItem> applied = [];
        RoomDisappearingViewModel vm = Actions(FailingSession(timesOut), applied).Disappearing;
        vm.OpenCommand.Execute(null);
        vm.SelectCommand.Execute(86400);

        await vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.IsOpen);
        Assert.True(vm.SaveFailed);
        Assert.Equal(0, vm.SelectedSeconds);
        Assert.Empty(applied);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Mute_ThatIsNotSaved_KeepsTheDialogOpen(bool timesOut)
    {
        List<ConversationRoomItem> applied = [];
        FakeActiveRoomContext room = NewContext();
        MuteConversationDialogViewModel vm = new(FailingSession(timesOut), new LocalizationService(), new FakeTimeProvider(), room, room.Find, applied.Add);
        await vm.OpenOrUnmuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        await vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.IsOpen);
        Assert.True(vm.SaveFailed);
        Assert.Empty(applied);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RoomProfile_ThatIsNotSaved_KeepsTheDialogOpen(bool timesOut)
    {
        int applied = 0;
        EditRoomProfileDialogViewModel vm = new(
            FailingSession(timesOut).RoomManagement,
            new LocalizationService(),
            NewContext().Find,
            static _ => Task.FromResult<PickedMediaFile?>(null),
            (_, _) => applied++);
        vm.Open(NewRoom(), null, "T", 0);

        await vm.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.IsOpen);
        Assert.True(vm.SaveFailed);
        Assert.Equal(0, applied);
    }

    [Fact]
    public async Task NewGroup_ThatIsRefusedWithoutAnException_KeepsTheDialogOpen()
    {
        GroupHarness h = new();
        _ = h.Session.RoomDirectory.CreateChannelAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<ConversationRoomItem?>(NewRoom() with { RoomId = Guid.Empty }));
        await h.FillAsync().ConfigureAwait(true);

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(h.Vm.IsOpen);
        Assert.True(h.Vm.SaveFailed);
        Assert.Empty(h.Opened);
    }

    [Fact]
    public async Task ADefect_IsShownNextToTheControlAndStillReachesTheFaultBoundary()
    {
        const string Marker = "save-failure-defect";
        bool recorded = false;
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
            => recorded |= e.Exception.InnerExceptions.Any(static x => x.Message == Marker);

        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            IWorkspaceSession session = TestSessions.Substitute();
            _ = session.RoomManagement.SetRoomSharingBlockedAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromException<OpStatus>(new InvalidOperationException(Marker)));
            RoomSharingBlockedViewModel vm = new(session.RoomManagement, new LocalizationService(), NewContext(), static () => true, static () => false, static _ => { });

            await vm.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(vm.SaveFailed);
            GC.Collect();
            GC.WaitForPendingFinalizers();

            Assert.True(recorded);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }
    }

    [Fact]
    public async Task AFatalFailure_IsNotSwallowed()
    {
        IWorkspaceSession session = TestSessions.Substitute();
        _ = session.RoomManagement.SetRoomSharingBlockedAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<OpStatus>(new InsufficientMemoryException()));
        RoomSharingBlockedViewModel vm = new(session.RoomManagement, new LocalizationService(), NewContext(), static () => true, static () => false, static _ => { });

        _ = await Assert.ThrowsAsync<InsufficientMemoryException>(() => vm.ToggleCommand.ExecuteAsync(null)).ConfigureAwait(true);

        Assert.False(vm.SaveFailed);
    }

    private sealed class GroupHarness
    {
        public IWorkspaceSession Session { get; } = TestSessions.Substitute();

        public List<ConversationRoomItem> Opened { get; } = [];

        public int Reloads { get; private set; }

        public CreateGroupDialogViewModel Vm { get; }

        public GroupHarness()
        {
            DirectoryStub.Answers(this.Session, []);
            _ = this.Session.RoomDirectory.CreateChannelAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>?>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult<ConversationRoomItem?>(NewRoom()));
            _ = this.Session.Account.Returns(new FakeWorkspaceSession().Account);
            this.Vm = new CreateGroupDialogViewModel(
                this.Session,
                new LocalizationService(),
                static () => s_self,
                static _ => Task.FromResult<PickedMediaFile?>(new PickedMediaFile { FileName = "a.png", ContentType = "image/png", Data = [1] }),
                static _ => { },
                (room, _) =>
                {
                    this.Opened.Add(room);
                    return Task.CompletedTask;
                },
                _ =>
                {
                    this.Reloads++;
                    return Task.CompletedTask;
                });
        }

        public async Task FillAsync()
        {
            await this.Vm.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            this.Vm.Name = "Team";
            await this.Vm.PickAvatarCommand.ExecuteAsync(null).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task NewGroup_WhosePictureFails_IsOpenedOnceAndSaysSo(bool timesOut, bool failsAtProfile)
    {
        GroupHarness h = new();
        _ = h.Session.RoomManagement.UploadRoomAvatarAsync(Arg.Any<Guid>(), Arg.Any<PickedMediaFile>(), Arg.Any<CancellationToken>())
            .Returns(_ => !failsAtProfile && timesOut
                ? Task.FromException<(OpStatus, Guid)>(new TimeoutException())
                : Task.FromResult(failsAtProfile ? (OpStatus.Ok, Guid.CreateVersion7()) : (OpStatus.Forbidden, Guid.Empty)));
        _ = h.Session.RoomManagement.UpdateRoomProfileAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Answer(timesOut));
        await h.FillAsync().ConfigureAwait(true);

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(h.Vm.IsOpen);
        Assert.True(h.Vm.IsAvatarNotSetNoticeVisible);
        Assert.Equal(s_roomId, Assert.Single(h.Opened).RoomId);
        _ = h.Session.RoomDirectory.ReceivedWithAnyArgs(1).CreateChannelAsync(default!, default!, default, default, default);
    }

    [Fact]
    public async Task NewGroup_ThatGetsNoAnswer_SaysItMayExistAndReloadsTheList()
    {
        GroupHarness h = new();
        _ = h.Session.RoomDirectory.CreateChannelAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<ConversationRoomItem?>(new TimeoutException()));
        await h.FillAsync().ConfigureAwait(true);

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(h.Vm.IsOpen);
        Assert.True(h.Vm.MayAlreadyExist);
        Assert.False(h.Vm.SaveFailed);
        Assert.Equal(1, h.Reloads);
        Assert.Empty(h.Opened);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NewGroup_AnsweredAfterTheDialogWasReopened_LeavesTheNewDialog(bool created)
    {
        IWorkspaceSession session = LateFailureSession.Create(s_roomId);
        TaskCompletionSource<ConversationRoomItem?> answer = new();
        _ = session.RoomDirectory.CreateChannelAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>?>(), Arg.Any<CancellationToken>())
            .Returns(answer.Task);
        WorkspaceViewModel vm = await OpenWorkspaceAsync(session).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            CreateGroupDialogViewModel group = vm.CreateGroupDialog;
            await group.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            group.Name = "Team";
            Task confirm = group.ConfirmCommand.ExecuteAsync(null);

            group.CloseCommand.Execute(null);
            await group.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            answer.SetResult(created ? NewRoom() with { RoomId = Guid.CreateVersion7() } : null);
            await confirm.ConfigureAwait(true);

            Assert.True(group.IsOpen);
            Assert.False(group.SaveFailed);
            Assert.Equal(s_roomId, vm.Room.ActiveRoomId);
            Assert.Equal(created ? string.Empty : vm.L.SaveFailedNotice, vm.ActionBanner.Text);
        }
    }

    [Theory]
    [InlineData(LateFailureBannerHeadlessTests.Dialog.DisappearingTimer)]
    [InlineData(LateFailureBannerHeadlessTests.Dialog.GroupProfile)]
    public async Task Disappearing_AndGroupProfile_FailingAfterTheDialogClosed_StillSaySo(LateFailureBannerHeadlessTests.Dialog dialog)
    {
        IWorkspaceSession session = LateFailureSession.Create(s_roomId);
        WorkspaceViewModel vm = await OpenWorkspaceAsync(session).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await LateFailureSession.FailLateAsync(session, vm, dialog).ConfigureAwait(true);

            Assert.Equal(vm.L.SaveFailedNotice, vm.ActionBanner.Text);
        }
    }

    [Theory]
    [InlineData(LateFailureBannerHeadlessTests.Dialog.GroupUnanswered)]
    [InlineData(LateFailureBannerHeadlessTests.Dialog.GroupProfile)]
    [InlineData(LateFailureBannerHeadlessTests.Dialog.DisappearingTimer)]
    public async Task ALateFailure_StaysThroughOtherNotices_UntilItsDialogOpensAgain(LateFailureBannerHeadlessTests.Dialog dialog)
    {
        IWorkspaceSession session = LateFailureSession.Create(s_roomId);
        _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(
            new ContactsSnapshot { Friends = [new FriendContactItem { MemberId = s_self, DisplayName = "Anna", Email = "a@example.test" }] }));
        _ = session.RoomDirectory.OpenDirectConversationAsync(default).ReturnsForAnyArgs(Task.FromResult<ConversationRoomItem?>(null));
        WorkspaceViewModel vm = await OpenWorkspaceAsync(session).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.Contacts.RefreshAsync().ConfigureAwait(true);
            await LateFailureSession.FailLateAsync(session, vm, dialog).ConfigureAwait(true);
            string kept = vm.ActionBanner.Text;

            // An action of the banner's own empties what it said of the one before, and then says its failure.
            await vm.Contacts.Friends.FriendGroups.Single().Items.Single().OpenChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(vm.L.ActionFailedNotice + "\n" + kept, vm.ActionBanner.Text);

            await LateFailureSession.OpenAsync(vm, dialog).ConfigureAwait(true);
            Assert.Equal(vm.L.ActionFailedNotice, vm.ActionBanner.Text);
        }
    }

    [Theory]
    [InlineData(LateFailureBannerHeadlessTests.Dialog.GroupProfile)]
    [InlineData(LateFailureBannerHeadlessTests.Dialog.DisappearingTimer)]
    public async Task ALaterSaveThatSucceedsAfterItsDialogClosed_TakesTheFailureBack(LateFailureBannerHeadlessTests.Dialog dialog)
    {
        IWorkspaceSession session = LateFailureSession.Create(s_roomId);
        WorkspaceViewModel vm = await OpenWorkspaceAsync(session).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            TaskCompletionSource<OpStatus> first = new();
            TaskCompletionSource<OpStatus> second = new();
            if (dialog == LateFailureBannerHeadlessTests.Dialog.GroupProfile)
            {
                _ = session.RoomManagement.UpdateRoomProfileAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                    .Returns(first.Task, second.Task);
            }
            else
            {
                _ = session.RoomManagement.UpdateRoomManagementAsync(default, default, default, default, default, default)
                    .ReturnsForAnyArgs(first.Task, second.Task);
            }

            // Both saves are on their way before either answer; the first fails, the second succeeds.
            await LateFailureSession.OpenAsync(vm, dialog).ConfigureAwait(true);
            Task failing = LateFailureSession.SaveAndClose(vm, dialog);
            await LateFailureSession.OpenAsync(vm, dialog).ConfigureAwait(true);
            first.SetResult(OpStatus.Forbidden);
            await failing.ConfigureAwait(true);
            Assert.Equal(vm.L.SaveFailedNotice, vm.ActionBanner.Text);

            Task succeeding = LateFailureSession.SaveAndClose(vm, dialog);
            second.SetResult(OpStatus.Ok);
            await succeeding.ConfigureAwait(true);
            Assert.Equal(string.Empty, vm.ActionBanner.Text);
        }
    }

    private static async Task<WorkspaceViewModel> OpenWorkspaceAsync(IWorkspaceSession session)
    {
        WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), new FakeTimeProvider(), static () => { });
        await vm.InitializeAsync().ConfigureAwait(true);
        await vm.SelectRoomAsync(s_roomId).ConfigureAwait(true);
        return vm;
    }

    [Fact]
    public async Task RefusedGroup_IsAnsweredAsAFailureByTheSessionService()
    {
        IRoomSocketClient rooms = Substitute.For<IRoomSocketClient>();
        _ = rooms.CreateChannelAsync(default, default!, default!).ReturnsForAnyArgs(
            Task.FromResult(new OpenRoomOutcome(OpStatus.Forbidden, Guid.Empty, 0)));
        RoomSyncSessionService service = new(rooms, null!, null!, null!, TimeProvider.System, null!, null!, null!);

        Assert.Null(await service.CreateChannelAsync("Team", string.Empty, isPrivate: true, null, CancellationToken.None).ConfigureAwait(true));
    }

    [Fact]
    public async Task MarkAllRead_GoesOnAfterATimeOutAndKeepsThatRoomUnread()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        ConversationRoomItem failing = NewRoom() with { RoomId = Guid.CreateVersion7(), UnreadCount = 2, LastSeq = 2 };
        ConversationRoomItem marked = NewRoom() with { RoomId = Guid.CreateVersion7(), UnreadCount = 3, LastSeq = 3 };
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([failing, marked]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([failing, marked]));
        WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), new FakeTimeProvider(), static () => { });
        await using (vm.ConfigureAwait(true))
        {
            // Unanswered from the start: the first load already shows that room and tries to mark it read.
            _ = session.MarkReadAsync(failing.RoomId, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromException<OpStatus>(new TimeoutException()));
            await vm.InitializeAsync().ConfigureAwait(true);
            int before = vm.ConversationList.InternalUnreadTotal;

            await vm.ConversationList.MarkAllConversationsReadCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(vm.ConversationList.MarkAllFailed);
            _ = session.Received(1).MarkReadAsync(marked.RoomId, 3, Arg.Any<CancellationToken>());
            Assert.True(vm.ConversationList.InternalUnreadTotal > 0);
            Assert.True(vm.ConversationList.InternalUnreadTotal <= before);
            Assert.Equal(0, vm.ConversationList.Conversations.Single(c => c.RoomId == marked.RoomId).UnreadCount);
            Assert.Equal(2, vm.ConversationList.Conversations.Single(c => c.RoomId == failing.RoomId).UnreadCount);
        }
    }

    [Fact]
    public async Task MarkAllRead_AfterNoAnswer_DoesNotWaitForEachRoomInTurn()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        ConversationRoomItem[] rooms = [.. Enumerable.Range(1, 3).Select(_ => NewRoom() with { RoomId = Guid.CreateVersion7(), UnreadCount = 1, LastSeq = 1 })];
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), new FakeTimeProvider(), static () => { });
        await using (vm.ConfigureAwait(true))
        {
            // The first load shows a room and tries to mark it read; refused, so that all three stay unread.
            _ = session.MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Forbidden));
            await vm.InitializeAsync().ConfigureAwait(true);
            TaskCompletionSource<OpStatus> silent = new();
            int calls = 0;
            _ = session.MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
                .Returns(_ => ++calls == 1 ? Task.FromException<OpStatus>(new TimeoutException()) : silent.Task);

            Task all = vm.ConversationList.MarkAllConversationsReadCommand.ExecuteAsync(null);
            await UntilAsync(() => calls == 3).ConfigureAwait(true);

            Assert.True(vm.ConversationList.MarkAllFailed);
            silent.SetResult(OpStatus.Ok);
            await all.ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task MarkAllRead_OfManyRooms_RunsFourAtATimeAndRefreshesTheListOnce()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        ConversationRoomItem[] rooms = ManyUnreadRooms(50);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        int refreshes = 0;
        WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), new FakeTimeProvider(), () => refreshes++);
        await using (vm.ConfigureAwait(true))
        {
            // The first load shows a room and tries to mark it read; refused, so that all stay unread.
            _ = session.MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Forbidden));
            await vm.InitializeAsync().ConfigureAwait(true);
            Queue<TaskCompletionSource<OpStatus>> waiting = HoldMarkReads(session);
            refreshes = 0;
            int most = 0;
            // One refusal among them is an answer: the others stay four at a time.
            OpStatus next = OpStatus.RateLimited;

            Task all = vm.ConversationList.MarkAllConversationsReadCommand.ExecuteAsync(null);
            while (waiting.Count > 0)
            {
                most = Math.Max(most, waiting.Count);
                waiting.Dequeue().SetResult(next);
                next = OpStatus.Ok;
            }

            await all.ConfigureAwait(true);

            Assert.Equal(4, most);
            Assert.Equal(1, refreshes);
            Assert.Equal(1, vm.ConversationList.InternalUnreadTotal);
        }
    }

    // A guard: four at a time must not turn a silent server into one time limit for every four rooms.
    [Fact]
    public async Task MarkAllRead_WhenACallGetsNoAnswer_StartsAllTheRestAtOnce()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        ConversationRoomItem[] rooms = ManyUnreadRooms(9);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), new FakeTimeProvider(), static () => { });
        await using (vm.ConfigureAwait(true))
        {
            _ = session.MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Forbidden));
            await vm.InitializeAsync().ConfigureAwait(true);
            Queue<TaskCompletionSource<OpStatus>> waiting = HoldMarkReads(session);

            Task all = vm.ConversationList.MarkAllConversationsReadCommand.ExecuteAsync(null);
            waiting.Dequeue().SetException(new TimeoutException());
            await UntilAsync(() => waiting.Count == 8).ConfigureAwait(true);

            while (waiting.Count > 0)
            {
                waiting.Dequeue().SetResult(OpStatus.Ok);
            }

            await all.ConfigureAwait(true);
        }
    }

    private static ConversationRoomItem[] ManyUnreadRooms(int count)
        => [.. Enumerable.Range(1, count).Select(_ => NewRoom() with { RoomId = Guid.CreateVersion7(), UnreadCount = 1, LastSeq = 1 })];

    // Each later call waits in the queue until the test answers it.
    private static Queue<TaskCompletionSource<OpStatus>> HoldMarkReads(IWorkspaceSession session)
    {
        Queue<TaskCompletionSource<OpStatus>> waiting = new();
        _ = session.MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            TaskCompletionSource<OpStatus> answer = new();
            waiting.Enqueue(answer);
            return answer.Task;
        });
        return waiting;
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10).ConfigureAwait(true);
        }

        Assert.True(condition());
    }

    private static async Task<ProfileDialogViewModel> OpenProfileAsync(Func<Guid, Task> startChat, Func<Guid, Task<OpStatus>> addFriend)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        Guid colleague = Guid.CreateVersion7();
        _ = session.Profile.GetMemberProfileAsync(colleague, Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, new MemberProfileModel { MemberId = colleague, DisplayName = "Anna" }));
        ProfileDialogViewModel vm = new(
            new LocalizationService(),
            new FakeFilePickerService(),
            () => session.Profile,
            () => session.Account,
            onStartDirectChat: startChat,
            getRelationship: static _ => ContactRelationshipKind.None,
            onSendFriendRequest: addFriend);
        await vm.OpenMemberProfileAsync(colleague).ConfigureAwait(true);
        return vm;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Profile_WhoseChatDoesNotOpen_StaysOpen(bool timesOut)
    {
        Exception failure = timesOut ? new TimeoutException() : new InvalidOperationException("refused");
        ProfileDialogViewModel vm = await OpenProfileAsync(_ => Task.FromException(failure), static _ => Task.FromResult(OpStatus.Ok)).ConfigureAwait(true);

        await vm.Actions.SendMessageToMemberCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.IsOpen);
        Assert.True(vm.Notice.HasText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Profile_FriendRequestThatFails_IsNotShownAsSent(bool timesOut)
    {
        ProfileDialogViewModel vm = await OpenProfileAsync(
            static _ => Task.CompletedTask,
            _ => timesOut ? Task.FromException<OpStatus>(new TimeoutException()) : Task.FromResult(OpStatus.Forbidden)).ConfigureAwait(true);

        await vm.Actions.SendFriendRequestToMemberCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.Actions.CanSendFriendRequestToMember);
        Assert.Empty(vm.StatusBannerText);
        LocalizationService loc = new();
        Assert.Equal(timesOut ? loc.ActionUnconfirmedNotice : loc.OmnichannelErrorNoPermission, vm.Notice.Text);
    }

    private static IWorkspaceSession StrangerSession(bool allowed, string name)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        ServerAccountDescriptor account = session.Account with { MemberId = Guid.CreateVersion7(), OrganizationId = Guid.CreateVersion7(), ScopeKey = name };
        _ = session.Account.Returns(account);
        _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ContactsSnapshot { AllowStrangerMessages = allowed }));
        return session;
    }

    private static AppShellViewModel Shell()
        => FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false, preferencesStore: new FakeUserPreferencesStore());

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StrangerMessages_ThatIsNotSaved_GoesBackAndIsSentOnce(bool timesOut)
    {
        IWorkspaceSession session = StrangerSession(allowed: true, "a");
        _ = session.Contacts.SetStrangerMessagingPrivacyAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_ => Answer(timesOut));
        AppShellViewModel shell = Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(session).ConfigureAwait(true);
            Assert.True(shell.Settings.IsStrangerMessagesKnown);

            shell.Settings.AllowStrangerMessages = false;
            await UntilAsync(() => shell.Settings.StrangerSaveFailed).ConfigureAwait(true);

            Assert.True(shell.Settings.AllowStrangerMessages);
            _ = session.Contacts.ReceivedWithAnyArgs(1).SetStrangerMessagingPrivacyAsync(default, default);
        }
    }

    [Fact]
    public async Task StrangerMessages_FlippedTwice_SendsOneCallAtATimeAndKeepsTheLastChoice()
    {
        IWorkspaceSession session = StrangerSession(allowed: true, "a");
        TaskCompletionSource<OpStatus> first = new();
        _ = session.Contacts.SetStrangerMessagingPrivacyAsync(false, Arg.Any<CancellationToken>()).Returns(first.Task);
        _ = session.Contacts.SetStrangerMessagingPrivacyAsync(true, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        AppShellViewModel shell = Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(session).ConfigureAwait(true);

            shell.Settings.AllowStrangerMessages = false;
            shell.Settings.AllowStrangerMessages = true;
            _ = session.Contacts.ReceivedWithAnyArgs(1).SetStrangerMessagingPrivacyAsync(default, default);
            first.SetResult(OpStatus.Ok);
            await UntilAsync(() => session.Contacts.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == "SetStrangerMessagingPrivacyAsync") == 2).ConfigureAwait(true);

            Assert.True(shell.Settings.AllowStrangerMessages);
            Assert.False(shell.Settings.StrangerSaveFailed);
        }
    }

    [Fact]
    public async Task StrangerMessages_ShowTheActiveAccountAndSendOnlyToTheOneThatWasFlipped()
    {
        IWorkspaceSession a = StrangerSession(allowed: true, "a");
        IWorkspaceSession b = StrangerSession(allowed: false, "b");
        TaskCompletionSource<OpStatus> slow = new();
        _ = a.Contacts.SetStrangerMessagingPrivacyAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(slow.Task);
        _ = b.Contacts.SetStrangerMessagingPrivacyAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        AppShellViewModel shell = Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(a).ConfigureAwait(true);
            shell.Settings.AllowStrangerMessages = false;

            await shell.AttachSessionAsync(b).ConfigureAwait(true);
            Assert.False(shell.Settings.AllowStrangerMessages);
            _ = b.Contacts.DidNotReceiveWithAnyArgs().SetStrangerMessagingPrivacyAsync(default, default);
            shell.Settings.AllowStrangerMessages = true;
            slow.SetResult(OpStatus.Forbidden);
            await Task.Delay(50).ConfigureAwait(true);

            // The refusal of A's choice never touches the switch while B is on screen.
            Assert.True(shell.Settings.AllowStrangerMessages);
            Assert.False(shell.Settings.StrangerSaveFailed);
            _ = a.Contacts.Received(1).SetStrangerMessagingPrivacyAsync(false, Arg.Any<CancellationToken>());
            _ = a.Contacts.DidNotReceive().SetStrangerMessagingPrivacyAsync(true, Arg.Any<CancellationToken>());
            _ = b.Contacts.Received(1).SetStrangerMessagingPrivacyAsync(true, Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task StrangerMessages_WhoseValueIsNotKnown_ClaimsNoneAndIsDisabled()
    {
        IWorkspaceSession session = StrangerSession(allowed: true, "a");
        _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        AppShellViewModel shell = Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(session).ConfigureAwait(true);

            Assert.False(shell.Settings.IsStrangerMessagesKnown);
            Assert.False(shell.Settings.AllowStrangerMessages);
        }
    }
}
