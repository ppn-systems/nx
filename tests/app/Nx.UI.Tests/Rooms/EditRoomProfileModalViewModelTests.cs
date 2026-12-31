// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Rooms;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class EditRoomProfileModalViewModelTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000c101");
    private static readonly Guid s_oldAvatar = Guid.Parse("01930000-0000-7000-8000-00000000c1a1");
    private static readonly Guid s_otherRoomId = Guid.Parse("01930000-0000-7000-8000-00000000c102");
    private static readonly Guid s_newAvatar = Guid.Parse("01930000-0000-7000-8000-00000000c1a2");

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = Substitute.For<IWorkspaceSession>();

        public FakeActiveRoomContext Context { get; } = new() { ActiveRoomId = s_roomId, ActiveRoom = NewRoom() };

        public Guid ActiveRoomId
        {
            get => this.Context.ActiveRoomId;
            set => this.Context.ActiveRoomId = value;
        }

        public ConversationRoomItem? Room
        {
            get => this.Context.ActiveRoom;
            set => this.Context.ActiveRoom = value;
        }

        /// <summary>Puts another room on screen; the one shown before stays listed.</summary>
        public void Show(ConversationRoomItem room)
        {
            this.Context.Others[this.Context.ActiveRoom!.RoomId] = this.Context.ActiveRoom;
            this.Context.ActiveRoomId = room.RoomId;
            this.Context.ActiveRoom = room;
        }

        public PickedMediaFile? Picked { get; set; }

        public Task<PickedMediaFile?>? PendingPick { get; set; }

        public int PickerCalls { get; private set; }

        public List<(ConversationRoomItem Room, byte[]? Avatar)> Saved { get; } = [];

        public EditRoomProfileModalViewModel Vm { get; }

        public Harness(OpStatus updateStatus = OpStatus.Ok)
        {
            _ = this.Session.UpdateRoomProfileAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(updateStatus);
            _ = this.Session.UploadRoomAvatarAsync(Arg.Any<Guid>(), Arg.Any<PickedMediaFile>(), Arg.Any<CancellationToken>())
                .Returns((OpStatus.Ok, s_newAvatar));
            this.Vm = new EditRoomProfileModalViewModel(
                this.Session,
                new LocalizationService(),
                this.Context.Find,
                _ =>
                {
                    this.PickerCalls++;
                    return this.PendingPick ?? Task.FromResult(this.Picked);
                },
                (room, avatar) => this.Saved.Add((room, avatar)));
        }
    }

    private static ConversationRoomItem NewRoom() => new()
    {
        RoomId = s_roomId,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PublicChannel,
        Title = "Kênh cũ",
        Topic = "Chủ đề cũ",
        AvatarObjectId = s_oldAvatar,
    };

    private static PickedMediaFile NewFile() => new()
    {
        FileName = "a.png",
        ContentType = "image/png",
        Data = [1, 2, 3],
    };

    [Fact]
    public void Open_CopiesRoomFieldsAndSnapshotAndShowsModal()
    {
        Harness h = new();
        byte[] bytes = [9, 8];

        h.Vm.Open(NewRoom(), bytes, "KC", 4);

        Assert.True(h.Vm.IsOpen);
        Assert.Equal("Kênh cũ", h.Vm.Name);
        Assert.Equal("Chủ đề cũ", h.Vm.Topic);
        Assert.Equal(s_oldAvatar, h.Vm.AvatarObjectId);
        Assert.Same(bytes, h.Vm.AvatarBytes);
        Assert.Equal("KC", h.Vm.Initials);
        Assert.Equal(4, h.Vm.ColorIndex);
    }

    [Fact]
    public async Task Save_TrimsNameAndTopic_ClosesAndAppliesUpdatedRoomWithAvatarBytes()
    {
        Harness h = new();
        byte[] bytes = [7];
        h.Vm.Open(NewRoom(), bytes, "KC", 1);
        h.Vm.Name = "  Kênh mới  ";
        h.Vm.Topic = " Chủ đề mới ";

        await h.Vm.SaveCommand.ExecuteAsync(null);

        _ = await h.Session.Received(1).UpdateRoomProfileAsync(s_roomId, "Kênh mới", "Chủ đề mới", s_oldAvatar, Arg.Any<CancellationToken>());
        (ConversationRoomItem room, byte[]? avatar) = Assert.Single(h.Saved);
        Assert.Equal("Kênh mới", room.Title);
        Assert.Equal("Chủ đề mới", room.Topic);
        Assert.Equal(s_oldAvatar, room.AvatarObjectId);
        Assert.Same(bytes, avatar);
        Assert.False(h.Vm.IsOpen);
    }

    [Fact]
    public async Task Save_BlankName_StaysOpenWithoutSessionCall()
    {
        Harness h = new();
        h.Vm.Open(NewRoom(), null, "KC", 1);
        h.Vm.Name = "   ";

        await h.Vm.SaveCommand.ExecuteAsync(null);

        Assert.True(h.Vm.IsOpen);
        Assert.Empty(h.Saved);
        _ = await h.Session.DidNotReceive().UpdateRoomProfileAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Save_OpenedRoomGoneFromTheList_SendsNothingAndShowsTheFailure()
    {
        Harness h = new() { Room = null };
        h.Vm.Open(NewRoom(), null, "KC", 1);

        await h.Vm.SaveCommand.ExecuteAsync(null);

        Assert.True(h.Vm.IsOpen);
        Assert.True(h.Vm.SaveFailed);
        Assert.Empty(h.Saved);
        _ = await h.Session.DidNotReceive().UpdateRoomProfileAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Save_Failure_StaysOpenAndAppliesNothing()
    {
        Harness h = new(OpStatus.Forbidden);
        h.Vm.Open(NewRoom(), null, "KC", 1);

        await h.Vm.SaveCommand.ExecuteAsync(null);

        Assert.True(h.Vm.IsOpen);
        Assert.Empty(h.Saved);
    }

    [Fact]
    public async Task PickAvatar_BeforeTheDialogWasOpened_DoesNotOpenThePicker()
    {
        Harness h = new() { Picked = NewFile() };

        await h.Vm.PickAvatarCommand.ExecuteAsync(null);

        Assert.Equal(0, h.PickerCalls);
    }

    [Fact]
    public async Task PickAvatar_Cancelled_KeepsAvatar()
    {
        Harness h = new() { Picked = null };
        byte[] bytes = [5];
        h.Vm.Open(NewRoom(), bytes, "KC", 1);

        await h.Vm.PickAvatarCommand.ExecuteAsync(null);

        Assert.Equal(1, h.PickerCalls);
        Assert.Same(bytes, h.Vm.AvatarBytes);
        Assert.Equal(s_oldAvatar, h.Vm.AvatarObjectId);
        _ = await h.Session.DidNotReceive().UploadRoomAvatarAsync(Arg.Any<Guid>(), Arg.Any<PickedMediaFile>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PickAvatar_UploadOk_SetsObjectIdAndBytes()
    {
        PickedMediaFile file = NewFile();
        Harness h = new() { Picked = file };
        h.Vm.Open(NewRoom(), null, "KC", 1);

        await h.Vm.PickAvatarCommand.ExecuteAsync(null);

        _ = await h.Session.Received(1).UploadRoomAvatarAsync(s_roomId, file, Arg.Any<CancellationToken>());
        Assert.Equal(s_newAvatar, h.Vm.AvatarObjectId);
        Assert.Same(file.Data, h.Vm.AvatarBytes);
    }

    [Fact]
    public async Task SaveAndPickAvatar_AfterAnotherRoomBecameActive_GoToTheOpenedRoom()
    {
        Harness h = new() { Picked = NewFile() };
        ConversationRoomItem other = NewRoom() with { RoomId = s_otherRoomId, Title = "Phòng khác", Topic = "Khác" };
        h.Vm.Open(NewRoom(), null, "KC", 1);
        h.Show(other);

        await h.Vm.PickAvatarCommand.ExecuteAsync(null);
        h.Vm.Name = "Kênh mới";
        await h.Vm.SaveCommand.ExecuteAsync(null);

        _ = await h.Session.Received(1).UploadRoomAvatarAsync(s_roomId, h.Picked!, Arg.Any<CancellationToken>());
        _ = await h.Session.Received(1).UpdateRoomProfileAsync(s_roomId, "Kênh mới", "Chủ đề cũ", s_newAvatar, Arg.Any<CancellationToken>());
        Assert.Equal(s_roomId, Assert.Single(h.Saved).Room.RoomId);
    }

    [Fact]
    public async Task Save_RenamedElsewhereAndTopicTypedHere_KeepsBoth()
    {
        Harness h = new();
        h.Vm.Open(NewRoom(), null, "KC", 1);
        h.Room = NewRoom() with { Title = "Tên từ nơi khác" };
        h.Vm.Topic = "Chủ đề mới";

        await h.Vm.SaveCommand.ExecuteAsync(null);

        _ = await h.Session.Received(1).UpdateRoomProfileAsync(s_roomId, "Tên từ nơi khác", "Chủ đề mới", s_oldAvatar, Arg.Any<CancellationToken>());
        ConversationRoomItem saved = Assert.Single(h.Saved).Room;
        Assert.Equal("Tên từ nơi khác", saved.Title);
        Assert.Equal("Chủ đề mới", saved.Topic);
    }

    [Fact]
    public async Task Save_ManagedRoomRenamedByItsUnit_SendsTheNewNameForAnUntouchedOne()
    {
        Harness h = new();
        ConversationRoomItem managed = NewRoom() with { ManagedUnitKind = OrganizationUnitKind.Class };
        h.Vm.Open(managed, null, "KC", 1);
        h.Room = managed with { Title = "Lớp đổi tên" };
        h.Vm.Topic = "Chủ đề mới";

        await h.Vm.SaveCommand.ExecuteAsync(null);

        _ = await h.Session.Received(1).UpdateRoomProfileAsync(s_roomId, "Lớp đổi tên", "Chủ đề mới", s_oldAvatar, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Save_ManagedRoom_SendsExactlyTheNameTheRoomHolds_WhateverTheFieldSays(bool renamedMeanwhile)
    {
        Harness h = new();
        ConversationRoomItem managed = NewRoom() with { ManagedUnitKind = OrganizationUnitKind.Class, Title = "Lớp 7C " };
        h.Room = managed;
        h.Vm.Open(managed, null, "KC", 1);
        string now = renamedMeanwhile ? "Lớp 8C " : "Lớp 7C ";
        h.Room = managed with { Title = now };
        h.Vm.Name = "Tên khác";
        h.Vm.Topic = "Chủ đề mới";

        await h.Vm.SaveCommand.ExecuteAsync(null);

        _ = await h.Session.Received(1).UpdateRoomProfileAsync(s_roomId, now, "Chủ đề mới", s_oldAvatar, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Save_PictureChangedElsewhereAndNameTypedHere_SendsTheNewPictureAndTopic()
    {
        Harness h = new();
        h.Vm.Open(NewRoom(), [7], "KC", 1);
        h.Room = NewRoom() with { AvatarObjectId = s_newAvatar, Topic = "Chủ đề từ nơi khác" };
        h.Vm.Name = "Kênh mới";

        await h.Vm.SaveCommand.ExecuteAsync(null);

        _ = await h.Session.Received(1).UpdateRoomProfileAsync(s_roomId, "Kênh mới", "Chủ đề từ nơi khác", s_newAvatar, Arg.Any<CancellationToken>());
        (ConversationRoomItem room, byte[]? avatar) = Assert.Single(h.Saved);
        Assert.Equal(s_newAvatar, room.AvatarObjectId);
        Assert.Null(avatar);
    }

    [Fact]
    public async Task Save_SameFieldChangedOnBothSides_SendsTheTypedOne()
    {
        Harness h = new();
        h.Vm.Open(NewRoom(), null, "KC", 1);
        h.Room = NewRoom() with { Title = "Tên từ nơi khác" };
        h.Vm.Name = "Tên gõ ở đây";

        await h.Vm.SaveCommand.ExecuteAsync(null);

        _ = await h.Session.Received(1).UpdateRoomProfileAsync(s_roomId, "Tên gõ ở đây", "Chủ đề cũ", s_oldAvatar, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Save_RoomChangedWhileSaving_AppliesTheSentValuesOnTheRoomAsItIsThen()
    {
        Harness h = new();
        TaskCompletionSource<OpStatus> answer = new();
        _ = h.Session.UpdateRoomProfileAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(answer.Task);
        h.Vm.Open(NewRoom(), null, "KC", 1);
        h.Vm.Name = "Kênh mới";

        Task saving = h.Vm.SaveCommand.ExecuteAsync(null);
        h.Room = NewRoom() with { UnreadCount = 3 };
        answer.SetResult(OpStatus.Ok);
        await saving.ConfigureAwait(true);

        ConversationRoomItem saved = Assert.Single(h.Saved).Room;
        Assert.Equal(3, saved.UnreadCount);
        Assert.Equal("Kênh mới", saved.Title);
    }

    [Fact]
    public async Task Save_EmptiedTopic_SendsItEmpty()
    {
        Harness h = new();
        h.Vm.Open(NewRoom(), null, "KC", 1);
        h.Vm.Topic = string.Empty;

        await h.Vm.SaveCommand.ExecuteAsync(null);

        _ = await h.Session.Received(1).UpdateRoomProfileAsync(s_roomId, "Kênh cũ", string.Empty, s_oldAvatar, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PickAvatar_DialogClosedWhileThePickerIsOpen_UploadsNothing()
    {
        TaskCompletionSource<PickedMediaFile?> picker = new();
        Harness h = new() { PendingPick = picker.Task };
        h.Vm.Open(NewRoom(), null, "KC", 1);

        Task picking = h.Vm.PickAvatarCommand.ExecuteAsync(null);
        h.Vm.CloseCommand.Execute(null);
        picker.SetResult(NewFile());
        await picking.ConfigureAwait(true);

        _ = await h.Session.DidNotReceive().UploadRoomAvatarAsync(Arg.Any<Guid>(), Arg.Any<PickedMediaFile>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Close_HidesModal()
    {
        Harness h = new();
        h.Vm.Open(NewRoom(), null, "KC", 1);

        h.Vm.CloseCommand.Execute(null);

        Assert.False(h.Vm.IsOpen);
    }
}
