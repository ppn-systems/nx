// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.SharedMedia;

/// <summary>On the desktop the photo viewer stays open while another room is shown: it keeps acting on its own.</summary>
public sealed class PhotoViewerOwnRoomTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 22, 3, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000a466");
    private static readonly Guid s_otherRoom = Guid.Parse("01930000-0000-7000-8000-00000000b466");
    private static readonly Guid s_first = Guid.Parse("01930000-0000-7000-8000-00000000c466");
    private static readonly Guid s_second = Guid.Parse("01930000-0000-7000-8000-00000000d466");
    private static readonly Guid s_elsewhere = Guid.Parse("01930000-0000-7000-8000-00000000e466");
    private static readonly byte[] s_bytes = [1, 2, 3];

    [SingleThreadFact]
    public async Task Like_FromAnotherRoom_ReactsInTheViewersRoom()
    {
        Scene scene = new();
        _ = scene.Session.Reactions.ToggleReactionAsync(default, default, default!).ReturnsForAnyArgs(
            Task.FromResult<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)>((OpStatus.Ok, [new ReactionSummaryItem("👍", 3, true)])));
        WorkspaceViewModel vm = await scene.OpenViewerThenLeaveAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        await Viewer(vm).ToggleLikeCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await scene.Session.Reactions.Received(1).ToggleReactionAsync(s_room, s_first, "👍", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(3, Viewer(vm).SelectedPhoto!.LikeCount);
        Assert.True(Viewer(vm).SelectedPhoto!.LikedByMe);
        await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
        Assert.Equal(3, Assert.Single(Row(vm, s_first).Reactions).Count);
    }

    [SingleThreadFact]
    public async Task Like_RefusedFromAnotherRoom_KeepsTheCount_AndTellsTheViewer()
    {
        Scene scene = new();
        _ = scene.Session.Reactions.ToggleReactionAsync(default, default, default!).ReturnsForAnyArgs(
            Task.FromResult<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)>((OpStatus.Forbidden, [])));
        WorkspaceViewModel vm = await scene.OpenViewerThenLeaveAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        await Viewer(vm).ToggleLikeCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(2, Viewer(vm).SelectedPhoto!.LikeCount);
        Assert.False(Viewer(vm).SelectedPhoto!.LikedByMe);
        Assert.Equal(new LocalizationService().OmnichannelErrorNoPermission, Viewer(vm).Notice.Text);
        Assert.Empty(vm.ActionBanner.Text);
    }

    [SingleThreadFact]
    public async Task Like_RefusedAfterTheViewerWasClosed_IsToldInTheMainWindow()
    {
        Scene scene = new();
        TaskCompletionSource<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = scene.Session.Reactions.ToggleReactionAsync(default, default, default!).ReturnsForAnyArgs(_ => answer.Task);
        WorkspaceViewModel vm = await scene.OpenViewerThenLeaveAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Task like = Viewer(vm).ToggleLikeCommand.ExecuteAsync(null);
        Viewer(vm).CloseCommand.Execute(null);
        answer.SetResult((OpStatus.Forbidden, []));
        await like.ConfigureAwait(true);

        Assert.Equal(new LocalizationService().OmnichannelErrorNoPermission, vm.ActionBanner.Text);
    }

    [SingleThreadFact]
    public async Task Forward_FromAnotherRoom_SharesTheViewersMessage()
    {
        Scene scene = new();
        WorkspaceViewModel vm = await scene.OpenViewerThenLeaveAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Viewer(vm).SharePhotoCommand.Execute(null);

        Assert.True(vm.MessageTimeline.ShareDialog.IsOpen);
        Assert.Contains("first picture", vm.MessageTimeline.ShareDialog.SourcePreviewText, StringComparison.Ordinal);
    }

    [SingleThreadFact]
    public async Task PictureMovedTo_FromAnotherRoom_IsLoaded()
    {
        Scene scene = new();
        // Nothing comes while the room is shown, so the second picture is still to be loaded afterwards.
        _ = scene.Session.Objects.DownloadObjectBytesAsync(default).ReturnsForAnyArgs(Task.FromResult<byte[]?>(null));
        WorkspaceViewModel vm = await scene.OpenViewerThenLeaveAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        _ = scene.Session.Objects.DownloadObjectBytesAsync(default).ReturnsForAnyArgs(Task.FromResult<byte[]?>(s_bytes));

        Viewer(vm).NextPhotoCommand.Execute(null);

        Assert.Equal(s_second, Viewer(vm).SelectedPhoto!.MessageId);
        Assert.Equal(s_bytes, Viewer(vm).SelectedPhoto!.ImageBytes);
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Recalled_WhileTheViewerIsOpen_LeavesTheViewer(bool anotherRoomShown)
    {
        Scene scene = new();
        WorkspaceViewModel vm = anotherRoomShown
            ? await scene.OpenViewerThenLeaveAsync().ConfigureAwait(true)
            : await scene.OpenViewerAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        PhotoFilmstripItemViewModel recalled = Viewer(vm).SelectedPhoto!;

        scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(Recall(scene.First));

        Assert.Equal(s_second, Assert.Single(Viewer(vm).AllPhotos).MessageId);
        Assert.Equal(s_second, Viewer(vm).SelectedPhoto!.MessageId);
        Assert.Equal("1 / 1", Viewer(vm).PositionText);
        Assert.DoesNotContain(recalled, Viewer(vm).DateGroups.SelectMany(g => g.Items));
        Assert.True(Viewer(vm).IsOpen);
    }

    [SingleThreadFact]
    public async Task Recalled_EveryPicture_ClosesTheViewer()
    {
        Scene scene = new();
        WorkspaceViewModel vm = await scene.OpenViewerThenLeaveAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(Recall(scene.First));
        scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(Recall(scene.Second));

        Assert.False(Viewer(vm).IsOpen);
    }

    [SingleThreadTheory]
    [InlineData("save")]
    [InlineData("copy")]
    public async Task Recalled_WhileItsBytesAreOnTheirWay_IsNotWritten(string action)
    {
        Scene scene = new();
        TaskCompletionSource<byte[]?> download = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = scene.Session.Objects.DownloadObjectBytesAsync(default).ReturnsForAnyArgs(_ => download.Task);
        WorkspaceViewModel vm = await scene.OpenViewerThenLeaveAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Viewer(vm).SelectedPhoto!.ImageBytes = null;

        Task running = action == "save"
            ? Viewer(vm).SaveImageCommand.ExecuteAsync(null)
            : Viewer(vm).CopyImageCommand.ExecuteAsync(null);
        scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(Recall(scene.First));
        download.SetResult(s_bytes);
        await running.ConfigureAwait(true);

        Assert.Empty(scene.Picker.SavedFiles);
        Assert.Empty(scene.Copied);
    }

    [SingleThreadFact]
    public async Task DeletedForMe_WhileTheViewerIsOpen_LeavesTheViewer()
    {
        Scene scene = new();
        WorkspaceViewModel vm = await scene.OpenViewerAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Row(vm, s_first).DeleteForMeCommand.Execute(null);

        Assert.Equal(s_second, Assert.Single(Viewer(vm).AllPhotos).MessageId);
    }

    [SingleThreadFact]
    public async Task RemovedOnTheServer_IsGoneAfterTheReload()
    {
        Scene scene = new();
        WorkspaceViewModel vm = await scene.OpenViewerAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        // The newer picture is missing from a page that reaches further back than it: it is gone, not paged out.
        scene.Serve(scene.First);

        await vm.InitializeAsync().ConfigureAwait(true);

        Assert.Equal(s_first, Assert.Single(Viewer(vm).AllPhotos).MessageId);
    }

    [SingleThreadFact]
    public async Task RemovedWhileTheRoomsRowsWereDropped_IsGoneWhenTheRoomIsOpenedAgain()
    {
        Scene scene = new();
        WorkspaceViewModel vm = await scene.OpenViewerThenLeaveAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        // A resync drops the rows of every room but the shown one.
        await vm.InitializeAsync().ConfigureAwait(true);
        scene.Serve(scene.First);

        await vm.SelectRoomAsync(s_room).ConfigureAwait(true);

        Assert.Equal(s_first, Assert.Single(Viewer(vm).AllPhotos).MessageId);
    }

    [SingleThreadFact]
    public async Task Forward_WhenTheRoomsRowsWereDropped_SaysSoInTheViewer()
    {
        Scene scene = new();
        WorkspaceViewModel vm = await scene.OpenViewerThenLeaveAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await vm.InitializeAsync().ConfigureAwait(true);

        Viewer(vm).SharePhotoCommand.Execute(null);

        Assert.False(vm.MessageTimeline.ShareDialog.IsOpen);
        Assert.Equal(new LocalizationService().AttachmentUnavailableNotice, Viewer(vm).Notice.Text);
    }

    [SingleThreadFact]
    public async Task OverseenRoomOfTheViewer_SurvivesAReloadWhileAnotherRoomIsShown()
    {
        Scene scene = new(overseen: true);
        WorkspaceViewModel vm = await scene.OpenViewerThenLeaveAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        // An overseen room is in no list of the member's own.
        scene.List(Chat(s_otherRoom));

        await vm.InitializeAsync().ConfigureAwait(true);

        Assert.True(Viewer(vm).IsOpen);
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Expired_WhileTheViewerIsOpen_LeavesTheViewer(bool anotherRoomShown)
    {
        Scene scene = new(firstExpires: s_now.AddMinutes(5));
        WorkspaceViewModel vm = anotherRoomShown
            ? await scene.OpenViewerThenLeaveAsync().ConfigureAwait(true)
            : await scene.OpenViewerAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        scene.Time.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal(2, Viewer(vm).AllPhotos.Count);
        scene.Time.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(s_second, Assert.Single(Viewer(vm).AllPhotos).MessageId);
    }

    [SingleThreadFact]
    public async Task ViewersRoomRemoved_WhileAnotherIsShown_ClosesTheViewer()
    {
        Scene scene = new();
        WorkspaceViewModel vm = await scene.OpenViewerThenLeaveAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        scene.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_room, false);

        Assert.False(Viewer(vm).IsOpen);
    }

    [SingleThreadFact]
    public async Task ViewersRoomRemoved_WhileItIsShown_ClosesTheViewer()
    {
        Scene scene = new();
        WorkspaceViewModel vm = await scene.OpenViewerAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        scene.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_room, false);

        Assert.False(Viewer(vm).IsOpen);
    }

    [SingleThreadFact]
    public async Task ShownRoomRemoved_LeavesTheViewerOfAnotherRoomOpen()
    {
        Scene scene = new();
        WorkspaceViewModel vm = await scene.OpenViewerThenLeaveAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        scene.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_otherRoom, false);

        Assert.True(Viewer(vm).IsOpen);
    }

    [SingleThreadFact]
    public async Task SignedOut_ClosesTheViewer()
    {
        Scene scene = new();
        WorkspaceViewModel vm = await scene.OpenViewerThenLeaveAsync().ConfigureAwait(true);

        await vm.DisposeAsync().ConfigureAwait(true);

        Assert.False(Viewer(vm).IsOpen);
    }

    [SingleThreadFact]
    public async Task OverseenRoom_OfAClosedViewer_LeavesTheListOnTheNextReload()
    {
        Scene scene = new(overseen: true);
        WorkspaceViewModel vm = await scene.OpenViewerAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Viewer(vm).CloseCommand.Execute(null);
        await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
        scene.List(Chat(s_otherRoom));

        await vm.InitializeAsync().ConfigureAwait(true);

        Assert.Equal(s_otherRoom, Assert.Single(vm.ConversationList.Conversations).RoomId);
    }

    public static TheoryData<string, string, bool> Withdrawals()
    {
        TheoryData<string, string, bool> data = [];
        foreach (string cause in new[] { "roomRemoved", "deletedForMe", "historyCleared", "reloaded" })
        {
            foreach (string action in new[] { "save", "copy" })
            {
                data.Add(cause, action, false);
                data.Add(cause, action, true);
            }
        }

        return data;
    }

    [SingleThreadTheory]
    [MemberData(nameof(Withdrawals))]
    public async Task ActionInFlight_WritesNothing_ThoughTheViewerWasClosedOrReopened(string cause, string action, bool reopened)
    {
        Scene scene = new();
        WorkspaceViewModel vm = await scene.OpenViewerAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        TaskCompletionSource<byte[]?> download = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = scene.Session.Objects.DownloadObjectBytesAsync(default).ReturnsForAnyArgs(_ => download.Task);
        _ = scene.Session.RoomPreferences.ClearRoomHistoryAsync(default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        Viewer(vm).SelectedPhoto!.ImageBytes = null;

        Task running = action == "save"
            ? Viewer(vm).SaveImageCommand.ExecuteAsync(null)
            : Viewer(vm).CopyImageCommand.ExecuteAsync(null);
        if (reopened)
        {
            await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
            vm.MessageTimeline.OpenPhotoViewer(s_elsewhere);
            await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
        }
        else
        {
            Viewer(vm).CloseCommand.Execute(null);
        }

        switch (cause)
        {
            case "roomRemoved":
                scene.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_room, false);
                break;
            case "deletedForMe":
                Row(vm, s_first).DeleteForMeCommand.Execute(null);
                break;
            case "historyCleared":
                await vm.Room.RoomActions.ClearHistoryCommand.ThenConfirmAsync(vm.Room.RoomActions.Confirmation).ConfigureAwait(true);
                break;
            default:
                scene.Serve();
                await vm.InitializeAsync().ConfigureAwait(true);
                break;
        }

        download.SetResult(s_bytes);
        await running.ConfigureAwait(true);

        Assert.Empty(scene.Picker.SavedFiles);
        Assert.Empty(scene.Copied);
    }

    // The viewer can stand in its own window over rows that are held no longer: the clear still takes its photos.
    [SingleThreadFact]
    public async Task ClearedHistory_ClosesTheViewer_ThoughTheRoomHoldsNoRowsAnyMore()
    {
        Scene scene = new();
        WorkspaceViewModel vm = await scene.OpenViewerAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        _ = scene.Session.RoomPreferences.ClearRoomHistoryAsync(default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        vm.Room.RoomActions.ClearHistoryCommand.Execute(null);
        await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
        // A catch-up of a room that is not on screen drops its rows.
        scene.Session.CustomerConversations.OmnichannelMessagesCaughtUp += Raise.Event<Action<Guid>>(s_room);
        Assert.True(Viewer(vm).IsOpen);

        await vm.Room.RoomActions.Confirmation.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(Viewer(vm).IsOpen);
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActionInFlight_StillWrites_WhenNothingWasWithdrawn(bool reopened)
    {
        Scene scene = new();
        WorkspaceViewModel vm = await scene.OpenViewerAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        TaskCompletionSource<byte[]?> download = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = scene.Session.Objects.DownloadObjectBytesAsync(default).ReturnsForAnyArgs(_ => download.Task);
        Viewer(vm).SelectedPhoto!.ImageBytes = null;

        Task running = Viewer(vm).SaveImageCommand.ExecuteAsync(null);
        if (reopened)
        {
            await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
            vm.MessageTimeline.OpenPhotoViewer(s_elsewhere);
        }
        else
        {
            Viewer(vm).CloseCommand.Execute(null);
        }

        download.SetResult(s_bytes);
        await running.ConfigureAwait(true);

        _ = Assert.Single(scene.Picker.SavedFiles);
    }

    [SingleThreadFact]
    public async Task PictureOlderThanTheReloadedPage_Stays()
    {
        Scene scene = new();
        WorkspaceViewModel vm = await scene.OpenViewerAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        // The newest page no longer reaches back to the first picture.
        scene.Serve(scene.Second);

        await vm.InitializeAsync().ConfigureAwait(true);

        Assert.Equal([s_first, s_second], Viewer(vm).AllPhotos.Select(p => p.MessageId));
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyPage_TakesThePicturesOut_UnlessTheLoadFailed(bool failed)
    {
        Scene scene = new();
        WorkspaceViewModel vm = await scene.OpenViewerAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        scene.Serve();
        _ = scene.Session.LastMessageLoadFailed(s_room).Returns(failed);

        await vm.InitializeAsync().ConfigureAwait(true);

        Assert.Equal(failed, Viewer(vm).IsOpen);
    }

    [SingleThreadTheory]
    [InlineData("like")]
    [InlineData("save")]
    public async Task FailureOfTheFirstRoom_WhenTheViewerShowsAnother_IsToldInTheMainWindow(string action)
    {
        Scene scene = new();
        WorkspaceViewModel vm = await scene.OpenViewerAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        TaskCompletionSource<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = scene.Session.Reactions.ToggleReactionAsync(default, default, default!).ReturnsForAnyArgs(_ => answer.Task);
        TaskCompletionSource<byte[]?> download = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = scene.Session.Objects.DownloadObjectBytesAsync(default).ReturnsForAnyArgs(_ => download.Task);
        Viewer(vm).SelectedPhoto!.ImageBytes = null;

        Task running = action == "like"
            ? Viewer(vm).ToggleLikeCommand.ExecuteAsync(null)
            : Viewer(vm).SaveImageCommand.ExecuteAsync(null);
        await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
        vm.MessageTimeline.OpenPhotoViewer(s_elsewhere);
        answer.SetResult((OpStatus.Forbidden, []));
        download.SetResult(null);
        await running.ConfigureAwait(true);

        LocalizationService loc = new();
        Assert.Equal(action == "like" ? loc.OmnichannelErrorNoPermission : loc.AttachmentUnavailableNotice, vm.ActionBanner.Text);
        Assert.Empty(Viewer(vm).Notice.Text);
    }

    [SingleThreadTheory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task SaveOnAPhone_IsToldWhereTheViewerIs_AndACancelSaysNothing(bool saved, bool movedOn)
    {
        IFilePickerService phone = Substitute.For<IFilePickerService>();
        _ = phone.IsHandheld.Returns(true);
        TaskCompletionSource<bool> dialog = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = phone.SaveFileAsync(default!, default!, default).ReturnsForAnyArgs(_ => dialog.Task);
        Scene scene = new(picker: phone);
        WorkspaceViewModel vm = await scene.OpenViewerAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Task save = Viewer(vm).SaveImageCommand.ExecuteAsync(null);
        if (movedOn)
        {
            await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
            vm.MessageTimeline.OpenPhotoViewer(s_elsewhere);
        }

        dialog.SetResult(saved);
        await save.ConfigureAwait(true);

        string told = new LocalizationService().AttachmentSavedNotice;
        Assert.Equal(saved && !movedOn ? told : string.Empty, Viewer(vm).Notice.Text);
        Assert.Equal(saved && movedOn ? told : string.Empty, vm.ActionBanner.Text);
    }

    private static PhotoViewerViewModel Viewer(WorkspaceViewModel vm) => vm.MessageTimeline.PhotoViewer;

    private static MessageEntryViewModel Row(WorkspaceViewModel vm, Guid messageId)
        => vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == messageId);

    private static ChatMessageItem Recall(ChatMessageItem message)
        => message with { IsRecalled = true, Attachment = null, Body = string.Empty, ModSeq = 100 };

    private static ConversationRoomItem Chat(Guid roomId) => new()
    {
        RoomId = roomId,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PrivateChannel,
        Title = "Team",
        LastSeq = 2,
    };

    private static ChatMessageItem Picture(Guid roomId, Guid messageId, long seq, string body, byte[]? bytes) => new()
    {
        MessageId = messageId,
        RoomId = roomId,
        RoomSeq = seq,
        SenderId = s_elsewhere,
        SenderName = "Anna",
        Body = body,
        CreatedAtUtc = s_now.AddMinutes(-10),
        Attachment = ChatAttachmentPreview.Create(messageId, "a.png", "image/png", 3, bytes),
    };

    private sealed class Scene
    {
        private readonly IFilePickerService? _picker;

        public Scene(DateTimeOffset? firstExpires = null, bool overseen = false, IFilePickerService? picker = null)
        {
            _picker = picker;
            this.First = Picture(s_room, s_first, 1, "first picture", s_bytes) with
            {
                Reactions = [new ReactionSummaryItem("👍", 2, false)],
                ExpiresAtUtc = firstExpires,
            };
            this.Second = Picture(s_room, s_second, 2, "second picture", null);
            this.Session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
            this.List(Chat(s_room) with { IsOverseeReadOnly = overseen }, Chat(s_otherRoom));
            _ = this.Session.LoadMessagesAsync(s_otherRoom, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Picture(s_otherRoom, s_elsewhere, 1, "other", s_bytes)]));
            _ = this.Session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ContactsSnapshot()));
            _ = this.Session.Objects.TryReadCachedObjectBytesAsync(default).ReturnsForAnyArgs(Task.FromResult<byte[]?>(null));
            _ = this.Session.Objects.DownloadObjectBytesAsync(default).ReturnsForAnyArgs(Task.FromResult<byte[]?>(s_bytes));
            this.Serve(this.First, this.Second);
        }

        public IWorkspaceSession Session { get; }

        public ChatMessageItem First { get; }

        public ChatMessageItem Second { get; }

        public FakeTimeProvider Time { get; } = new(s_now);

        public FakeFilePickerService Picker { get; } = new();

        public List<byte[]> Copied { get; } = [];

        public void List(params ConversationRoomItem[] rooms)
        {
            _ = this.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
            _ = this.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        }

        public void Serve(params ChatMessageItem[] messages)
            => _ = this.Session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>(messages));

        public async Task<WorkspaceViewModel> OpenViewerAsync()
        {
            WorkspaceViewModel vm = new(this.Session, new SingleThreadUIDispatcher(), new LocalizationService(), _picker ?? this.Picker, this.Time, static () => { }, clipboardImageWriter: bytes =>
            {
                this.Copied.Add(bytes);
                return Task.CompletedTask;
            });
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
            vm.MessageTimeline.PhotoViewer.UseExternalWindow = true;
            vm.MessageTimeline.OpenPhotoViewer(s_first);
            return vm;
        }

        public async Task<WorkspaceViewModel> OpenViewerThenLeaveAsync()
        {
            WorkspaceViewModel vm = await this.OpenViewerAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
            return vm;
        }
    }
}
