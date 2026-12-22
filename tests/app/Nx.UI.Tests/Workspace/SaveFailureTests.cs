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
using Nx.UI.Tests.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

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
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        _ = session.UpdateRoomManagementAsync(Arg.Any<Guid>(), Arg.Any<RoomMemberPermissions>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(_ => Answer(timesOut));
        _ = session.SetRoomSharingBlockedAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_ => Answer(timesOut));
        _ = session.SetRoomPreferenceAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(_ => Answer(timesOut));
        _ = session.SetRoomNotifyLevelAsync(Arg.Any<Guid>(), Arg.Any<NotifyLevel>(), Arg.Any<CancellationToken>()).Returns(_ => Answer(timesOut));
        _ = session.UpdateRoomProfileAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Answer(timesOut));
        return session;
    }

    private static RoomActionsViewModel Actions(IWorkspaceSession session, List<ConversationRoomItem> applied)
        => new(
            session,
            new LocalizationService(),
            new FakeTimeProvider(),
            NewContext(),
            static () => true,
            static () => false,
            applied.Add,
            static () => { },
            static _ => { },
            static _ => Task.CompletedTask);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PermissionSwitch_ThatIsNotSaved_GoesBackAndIsSentOnce(bool timesOut)
    {
        IWorkspaceSession session = FailingSession(timesOut);
        List<ConversationRoomItem> applied = [];
        RoomManagementViewModel vm = new(session, NewContext(), static () => true, applied.Add, new LocalizationService());
        vm.Load(NewRoom());

        vm.AllowPinMessages = true;

        Assert.False(vm.AllowPinMessages);
        Assert.True(vm.AllowSendMessages);
        Assert.True(vm.SaveFailed);
        Assert.Empty(applied);
        _ = session.ReceivedWithAnyArgs(1).UpdateRoomManagementAsync(default, default, default, default, default, default);
    }

    [Fact]
    public async Task PermissionSwitch_ChangedTwice_TheFirstFailureDoesNotUndoTheSecond()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        TaskCompletionSource<OpStatus> first = new();
        TaskCompletionSource<OpStatus> second = new();
        TaskCompletionSource secondSent = new();
        _ = session.UpdateRoomManagementAsync(Arg.Any<Guid>(), Arg.Any<RoomMemberPermissions>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => first.Task,
                _ =>
                {
                    secondSent.SetResult();
                    return second.Task;
                });
        TaskCompletionSource<ConversationRoomItem> applied = new();
        RoomManagementViewModel vm = new(session, NewContext(), static () => true, applied.SetResult, new LocalizationService());
        vm.Load(NewRoom());

        vm.AllowPinMessages = true;
        vm.AllowCreateNotes = true;
        first.SetException(new TimeoutException());
        await secondSent.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
        Assert.True(vm.AllowPinMessages);
        Assert.True(vm.AllowCreateNotes);
        second.SetResult(OpStatus.Ok);
        ConversationRoomItem saved = await applied.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);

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
        RoomSharingBlockedViewModel vm = new(FailingSession(timesOut), new LocalizationService(), NewContext(), static () => true, static () => false, applied.Add);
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
        Assert.True(vm.SaveFailed);

        vm.SaveFailed = false;
        await vm.TogglePinCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.False(vm.IsPinned);
        Assert.True(vm.SaveFailed);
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
        MuteConversationModalViewModel vm = new(FailingSession(timesOut), new LocalizationService(), new FakeTimeProvider(), NewContext(), applied.Add);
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
        EditRoomProfileModalViewModel vm = new(
            FailingSession(timesOut),
            new LocalizationService(),
            NewContext(),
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
        _ = h.Session.CreateChannelAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(NewRoom() with { RoomId = Guid.Empty }));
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
            IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
            _ = session.SetRoomSharingBlockedAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromException<OpStatus>(new InvalidOperationException(Marker)));
            RoomSharingBlockedViewModel vm = new(session, new LocalizationService(), NewContext(), static () => true, static () => false, static _ => { });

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
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        _ = session.SetRoomSharingBlockedAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<OpStatus>(new InsufficientMemoryException()));
        RoomSharingBlockedViewModel vm = new(session, new LocalizationService(), NewContext(), static () => true, static () => false, static _ => { });

        _ = await Assert.ThrowsAsync<InsufficientMemoryException>(() => vm.ToggleCommand.ExecuteAsync(null)).ConfigureAwait(true);

        Assert.False(vm.SaveFailed);
    }

    private sealed class GroupHarness
    {
        public IWorkspaceSession Session { get; } = Substitute.For<IWorkspaceSession>();

        public List<ConversationRoomItem> Opened { get; } = [];

        public CreateGroupModalViewModel Vm { get; }

        public GroupHarness()
        {
            _ = this.Session.LoadOrganizationDirectoryAsync(Arg.Any<CancellationToken>()).Returns([]);
            _ = this.Session.CreateChannelAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>?>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult(NewRoom()));
            this.Vm = new CreateGroupModalViewModel(
                this.Session,
                new LocalizationService(),
                static () => s_self,
                static _ => Task.FromResult<PickedMediaFile?>(new PickedMediaFile { FileName = "a.png", ContentType = "image/png", Data = [1] }),
                static _ => { },
                (room, _) =>
                {
                    this.Opened.Add(room);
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
        _ = h.Session.UploadRoomAvatarAsync(Arg.Any<Guid>(), Arg.Any<PickedMediaFile>(), Arg.Any<CancellationToken>())
            .Returns(_ => !failsAtProfile && timesOut
                ? Task.FromException<(OpStatus, Guid)>(new TimeoutException())
                : Task.FromResult(failsAtProfile ? (OpStatus.Ok, Guid.CreateVersion7()) : (OpStatus.Forbidden, Guid.Empty)));
        _ = h.Session.UpdateRoomProfileAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Answer(timesOut));
        await h.FillAsync().ConfigureAwait(true);

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(h.Vm.IsOpen);
        Assert.True(h.Vm.IsAvatarNotSetNoticeVisible);
        Assert.Equal(s_roomId, Assert.Single(h.Opened).RoomId);
        _ = h.Session.ReceivedWithAnyArgs(1).CreateChannelAsync(default!, default!, default, default, default);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NewGroup_ThatIsNotCreated_KeepsTheDialogOpen(bool timesOut)
    {
        GroupHarness h = new();
        Exception failure = timesOut ? new TimeoutException() : new InvalidOperationException("refused");
        _ = h.Session.CreateChannelAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<ConversationRoomItem>(failure));
        await h.FillAsync().ConfigureAwait(true);

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(h.Vm.IsOpen);
        Assert.True(h.Vm.SaveFailed);
        Assert.Empty(h.Opened);
    }

    [Fact]
    public async Task MarkAllRead_GoesOnAfterATimeOutAndKeepsThatRoomUnread()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        ConversationRoomItem failing = NewRoom() with { RoomId = Guid.CreateVersion7(), UnreadCount = 2, LastSeq = 2 };
        ConversationRoomItem marked = NewRoom() with { RoomId = Guid.CreateVersion7(), UnreadCount = 3, LastSeq = 3 };
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([failing, marked]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([failing, marked]));
        WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), new FakeTimeProvider(), static () => { });
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            _ = session.MarkReadAsync(failing.RoomId, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Task.FromException(new TimeoutException()));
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

    private static async Task<ProfileModalViewModel> OpenProfileAsync(Func<Guid, Task> startChat, Func<Guid, Task> addFriend)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        Guid colleague = Guid.CreateVersion7();
        _ = session.GetMemberProfileAsync(colleague, Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, new MemberProfileModel { MemberId = colleague, DisplayName = "Anna" }));
        ProfileModalViewModel vm = new(
            new LocalizationService(),
            new InMemoryFilePickerService(),
            () => session,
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
        ProfileModalViewModel vm = await OpenProfileAsync(_ => Task.FromException(failure), static _ => Task.CompletedTask).ConfigureAwait(true);

        await vm.SendMessageToMemberCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.IsOpen);
        Assert.True(vm.ActionFailed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Profile_FriendRequestThatFails_IsNotShownAsSent(bool timesOut)
    {
        // A refusal completes the callback and leaves the relationship as it was.
        ProfileModalViewModel vm = await OpenProfileAsync(
            static _ => Task.CompletedTask,
            _ => timesOut ? Task.FromException(new TimeoutException()) : Task.CompletedTask).ConfigureAwait(true);

        await vm.SendFriendRequestToMemberCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.CanSendFriendRequestToMember);
        Assert.Empty(vm.StatusBannerText);
        Assert.True(vm.ActionFailed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StrangerMessages_ThatIsNotSaved_GoesBackIsStoredAndIsSentOnce(bool timesOut)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        _ = session.SetStrangerMessagingPrivacyAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_ => Answer(timesOut));
        InMemoryUserPreferencesStore store = new();
        AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), startInWorkspace: false, preferencesStore: store);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(session).ConfigureAwait(true);
            Assert.NotNull(shell.ActiveWorkspace);
            Assert.True(shell.Settings.AllowStrangerMessages);

            shell.Settings.AllowStrangerMessages = false;

            Assert.True(shell.Settings.AllowStrangerMessages);
            Assert.True(shell.Settings.StrangerSaveFailed);
            Assert.True((await store.LoadAsync().ConfigureAwait(true)).AllowStrangerMessages);
            _ = session.ReceivedWithAnyArgs(1).SetStrangerMessagingPrivacyAsync(default, default);
        }
    }
}
