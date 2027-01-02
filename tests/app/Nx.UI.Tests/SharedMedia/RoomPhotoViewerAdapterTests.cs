// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.ViewModels.Workspace;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Text;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Xunit;

namespace Nx.UI.Tests.SharedMedia;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomPhotoViewerAdapterTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000d1aa");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = TestSessions.Substitute();

        public IFilePickerService Picker { get; } = Substitute.For<IFilePickerService>();

        public FakeActiveRoomContext Context { get; } = new();

        public FakeTimeProvider Time { get; } = new(s_now);

        public LocalizationService Loc { get; } = new();

        public List<ChatMessageItem> Messages { get; } = [];

        public bool HasMessageList { get; set; } = true;

        public List<byte[]> Copied { get; } = [];

        public Dictionary<Guid, RemovedFileKind> RemovedFiles { get; } = [];

        public List<(Guid MessageId, IReadOnlyList<ReactionSummaryItem> Updated)> Toggled { get; } = [];

        public List<ChatMessageItem> Shared { get; } = [];

        public RoomPhotoViewerAdapter Adapter { get; }

        public Harness(bool withRoom = true, bool withWriter = true)
        {
            if (withRoom)
            {
                this.Context.ActiveRoomId = s_roomId;
                this.Context.ActiveRoom = new ConversationRoomItem
                {
                    RoomId = s_roomId,
                    Section = WorkspaceSection.InternalChat,
                    Kind = ConversationKind.PublicChannel,
                    Title = "Team",
                };
            }

            Func<byte[], Task>? writer = null;
            if (withWriter)
            {
                writer = bytes =>
                {
                    this.Copied.Add(bytes);
                    return Task.CompletedTask;
                };
            }

            this.Adapter = new RoomPhotoViewerAdapter(
                this.Session,
                this.Loc,
                this.Time,
                this.Context,
                this.Picker,
                writer,
                roomId => roomId == s_roomId && this.HasMessageList ? this.Messages : null,
                (_, id, updated) => this.Toggled.Add((id, updated)),
                this.Shared.Add,
                new WorkspaceViewModel(ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions), Substitute.For<IUIDispatcher>(), this.Loc, this.Picker, this.Time).ActionBanner,
                roomId => this.Context.ActiveRoom is { BlocksSharing: true } shown && shown.RoomId == roomId,
                // The room stays, whichever one is shown by now.
                roomId => this.Context.ActiveRoom! with { RoomId = roomId },
                Substitute.For<IUIDispatcher>(),
                _ => false,
                id => this.RemovedFiles.GetValueOrDefault(id));
        }

        public ChatMessageItem Add(
            Guid? id = null,
            bool image = true,
            bool recalled = false,
            DateTimeOffset? at = null,
            byte[]? bytes = null,
            Guid? objectId = null,
            IReadOnlyList<ReactionSummaryItem>? reactions = null,
            string sender = "Lan Anh")
        {
            ChatMessageItem msg = new()
            {
                MessageId = id ?? Guid.NewGuid(),
                RoomId = s_roomId,
                RoomSeq = this.Messages.Count + 1,
                SenderId = Guid.NewGuid(),
                SenderName = sender,
                IsRecalled = recalled,
                CreatedAtUtc = at ?? s_now,
                Reactions = reactions ?? [],
                Attachment = image
                    ? ChatAttachmentPreview.Create(objectId ?? Guid.NewGuid(), "a.png", "image/png", 10, bytes)
                    : ChatAttachmentPreview.Create(Guid.NewGuid(), "a.pdf", "application/pdf", 10),
            };
            this.Messages.Add(msg);
            return msg;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Refresh_PictureRemovedByAnAdministrator_PutsTheNoticeInItsPlace(bool isRowHeld)
    {
        Harness h = new();
        ChatMessageItem msg = h.Add(bytes: [1, 2, 3]);
        h.Adapter.Open(msg.MessageId);
        if (!isRowHeld)
        {
            h.Messages.Clear();
        }

        h.RemovedFiles[msg.MessageId] = RemovedFileKind.Picture;
        // Every action of the viewer looks at the room again first.
        h.Adapter.Viewer.UseExternalWindow = true;
        await h.Adapter.Viewer.ToggleLikeCommand.ExecuteAsync(null).ConfigureAwait(true);

        PhotoFilmstripItemViewModel shown = Assert.IsType<PhotoFilmstripItemViewModel>(h.Adapter.Viewer.SelectedPhoto);
        Assert.True(h.Adapter.Viewer.IsOpen);
        Assert.Equal((true, false, false), (shown.IsRemoved, shown.HasImageBytes, shown.HasThumbnail));
        Assert.Equal(h.Loc.Get("PictureRemovedByAdministrator"), shown.PlaceholderText);
        await h.Adapter.Viewer.CopyImageCommand.ExecuteAsync(null).ConfigureAwait(true);
        h.Adapter.Viewer.SharePhotoCommand.Execute(null);
        Assert.Empty(h.Copied);
        Assert.Empty(h.Shared);
        Assert.True(h.Adapter.Viewer.IsOpen);
    }

    [Fact]
    public async Task SelectingARemovedPicture_AsksForNoDownload()
    {
        Harness h = new();
        Guid objectId = Guid.NewGuid();
        ChatMessageItem removed = h.Add(objectId: objectId);
        ChatMessageItem shown = h.Add(bytes: [1]);
        // Nothing of it on the device: only the server could give it.
        _ = h.Session.Objects.TryReadCachedObjectBytesAsync(objectId, Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>(null));
        h.Adapter.Open(shown.MessageId);
        h.RemovedFiles[removed.MessageId] = RemovedFileKind.Picture;
        h.Messages[0] = removed with { Attachment = null, RemovedFile = RemovedFileKind.Picture };
        h.Session.ClearReceivedCalls();

        h.Adapter.Viewer.PreviousPhotoCommand.Execute(null);
        Assert.Equal(removed.MessageId, h.Adapter.Viewer.SelectedPhoto?.MessageId);
        await Task.Yield();

        _ = await h.Session.Objects.DidNotReceive().DownloadObjectBytesAsync(objectId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public void Open_WithoutActiveRoom_DoesNothing()
    {
        Harness h = new(withRoom: false);
        _ = h.Add();

        h.Adapter.Open(Guid.Empty);

        Assert.False(h.Adapter.Viewer.IsOpen);
    }

    [Fact]
    public void Open_WithoutCachedMessages_DoesNothing()
    {
        Harness h = new();
        _ = h.Add();
        h.HasMessageList = false;

        h.Adapter.Open(Guid.Empty);

        Assert.False(h.Adapter.Viewer.IsOpen);
    }

    [Fact]
    public void Open_NoImageMessages_LeavesTheViewerClosed()
    {
        Harness h = new();
        _ = h.Add(image: false);
        _ = h.Add(recalled: true);

        h.Adapter.Open(Guid.Empty);

        Assert.False(h.Adapter.Viewer.IsOpen);
        Assert.Empty(h.Adapter.Viewer.AllPhotos);
    }

    [Fact]
    public void Open_BuildsTheFilmstripFromNonRecalledImagesOnly()
    {
        Harness h = new();
        Guid object1 = Guid.NewGuid();
        ChatMessageItem first = h.Add(objectId: object1, sender: "Nguyễn Văn An", reactions: [new ReactionSummaryItem("👍", 3, true)]);
        _ = h.Add(recalled: true);
        _ = h.Add(image: false);
        ChatMessageItem last = h.Add(reactions: [new ReactionSummaryItem("❤", 2, false)]);

        h.Adapter.Open(Guid.Empty);

        Assert.True(h.Adapter.Viewer.IsOpen);
        Assert.Equal(2, h.Adapter.Viewer.AllPhotos.Count);
        PhotoFilmstripItemViewModel photo = h.Adapter.Viewer.AllPhotos[0];
        Assert.Equal(first.MessageId, photo.MessageId);
        Assert.Equal(object1, photo.ObjectId);
        Assert.Equal(VietnameseTextFolder.ExtractInitials("Nguyễn Văn An"), photo.SenderInitials);
        Assert.Equal(3, photo.LikeCount);
        Assert.True(photo.LikedByMe);
        Assert.Equal(last.MessageId, h.Adapter.Viewer.AllPhotos[1].MessageId);
        Assert.Equal(0, h.Adapter.Viewer.AllPhotos[1].LikeCount);
        Assert.False(h.Adapter.Viewer.AllPhotos[1].LikedByMe);
    }

    [Theory]
    [InlineData(WorkspaceSection.InternalChat, true)]
    [InlineData(WorkspaceSection.Omnichannel, false)]
    public async Task ARoomThatBlocksSharing_IsRefused_OnlyWhenItIsInternal(WorkspaceSection section, bool blocked)
    {
        Harness h = new();
        h.Context.ActiveRoom = h.Context.ActiveRoom! with { Section = section, IsSharingBlocked = true };
        ChatMessageItem msg = h.Add(bytes: [1, 2, 3]);

        h.Adapter.Open(msg.MessageId);
        await h.Adapter.CopyPhotoAsync(msg.MessageId).ConfigureAwait(true);
        h.Adapter.ShareMessage(msg.MessageId);

        Assert.Equal(blocked, h.Adapter.Viewer.IsSharingBlocked);
        Assert.Equal(blocked ? 0 : 1, h.Copied.Count);
        Assert.Equal(blocked ? 0 : 1, h.Shared.Count);
    }

    [Fact]
    public async Task CopyingFromABlockedRoom_AsksForNoBytes()
    {
        Harness h = new();
        h.Context.ActiveRoom = h.Context.ActiveRoom! with { IsSharingBlocked = true };
        ChatMessageItem msg = h.Add();

        await h.Adapter.CopyPhotoAsync(msg.MessageId).ConfigureAwait(true);

        _ = await h.Session.Objects.DidNotReceiveWithAnyArgs().TryReadCachedObjectBytesAsync(default, default).ConfigureAwait(true);
        _ = await h.Session.Objects.DidNotReceiveWithAnyArgs().DownloadObjectBytesAsync(default, default).ConfigureAwait(true);
    }

    // The clipboard is not written while a protected room is on screen, whichever room the picture is of.
    [Fact]
    public async Task ABlockedRoomShownWhileThePictureIsOnItsWay_CopiesNothing()
    {
        Harness h = new();
        TaskCompletionSource<byte[]?> read = new();
        ChatMessageItem msg = h.Add();
        _ = h.Session.Objects.TryReadCachedObjectBytesAsync(default, default).ReturnsForAnyArgs(read.Task);

        Task copy = h.Adapter.CopyPhotoAsync(msg.MessageId);
        h.Context.ActiveRoom = h.Context.ActiveRoom! with { RoomId = Guid.NewGuid(), IsSharingBlocked = true };
        read.SetResult([1, 2, 3]);
        await copy.ConfigureAwait(true);

        Assert.Empty(h.Copied);
    }

    [Fact]
    public async Task SharingBlockedWhileThePictureIsOnItsWay_CopiesNothing()
    {
        Harness h = new();
        TaskCompletionSource<byte[]?> read = new();
        ChatMessageItem msg = h.Add();
        _ = h.Session.Objects.TryReadCachedObjectBytesAsync(default, default).ReturnsForAnyArgs(read.Task);

        Task copy = h.Adapter.CopyPhotoAsync(msg.MessageId);
        h.Context.ActiveRoom = h.Context.ActiveRoom! with { IsSharingBlocked = true };
        read.SetResult([1, 2, 3]);
        await copy.ConfigureAwait(true);

        Assert.Empty(h.Copied);
    }

    [Fact]
    public void Open_FocusesTheTargetMessage()
    {
        Harness h = new();
        ChatMessageItem first = h.Add();
        _ = h.Add();

        h.Adapter.Open(first.MessageId);

        Assert.Equal(first.MessageId, h.Adapter.Viewer.SelectedPhoto!.MessageId);
        Assert.Equal("1 / 2", h.Adapter.Viewer.PositionText);
    }

    [Fact]
    public void Open_DateHeaders_UseTheRelativeFormatterForTodayAndYesterdayAndDayMonthOtherwise()
    {
        Harness h = new();
        DateTimeOffset today = s_now;
        DateTimeOffset yesterday = s_now.AddDays(-1);
        DateTimeOffset older = s_now.AddDays(-10);
        _ = h.Add(at: older);
        _ = h.Add(at: yesterday);
        _ = h.Add(at: today);

        h.Adapter.Open(Guid.Empty);

        IReadOnlyList<PhotoFilmstripItemViewModel> photos = h.Adapter.Viewer.AllPhotos;
        Assert.Equal(older.ToLocalTime().ToString("dd/MM", CultureInfo.InvariantCulture), photos[0].DateGroupHeader);
        Assert.Equal(RelativeTimeFormatter.FormatDateHeader(yesterday, s_now, h.Loc), photos[1].DateGroupHeader);
        Assert.Equal(RelativeTimeFormatter.FormatDateHeader(today, s_now, h.Loc), photos[2].DateGroupHeader);
        Assert.Equal(today.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), photos[2].DateGroupKey);
    }

    [Fact]
    public async Task Download_ReturnsTheCachedImageBytesWithoutASessionCall()
    {
        Harness h = new();
        byte[] bytes = [1, 2, 3];
        ChatMessageItem msg = h.Add(bytes: bytes);

        // The copy of the shared-media menu finds the picture by message.
        await h.Adapter.CopyPhotoAsync(msg.MessageId).ConfigureAwait(true);

        Assert.Equal(bytes, Assert.Single(h.Copied));
        _ = await h.Session.Objects.DidNotReceiveWithAnyArgs().DownloadObjectBytesAsync(default, default).ConfigureAwait(true);
        _ = await h.Session.Objects.DidNotReceiveWithAnyArgs().TryReadCachedObjectBytesAsync(default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Download_WithoutObjectId_ReturnsNull()
    {
        Harness h = new();
        ChatMessageItem msg = h.Add(objectId: Guid.Empty);
        h.Adapter.Open(msg.MessageId);

        await h.Adapter.Viewer.CopyImageCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Empty(h.Copied);
        _ = await h.Session.Objects.DidNotReceiveWithAnyArgs().DownloadObjectBytesAsync(default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Download_ReadsTheDiskCacheThenTheNetwork()
    {
        Harness h = new();
        Guid cachedObject = Guid.NewGuid();
        Guid remoteObject = Guid.NewGuid();
        byte[] diskBytes = [9, 9];
        byte[] netBytes = [7, 7, 7];
        _ = h.Session.Objects.TryReadCachedObjectBytesAsync(cachedObject, Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>(diskBytes));
        _ = h.Session.Objects.TryReadCachedObjectBytesAsync(remoteObject, Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>(null));
        _ = h.Session.Objects.DownloadObjectBytesAsync(remoteObject, Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>(netBytes));
        ChatMessageItem fromDisk = h.Add(objectId: cachedObject);
        ChatMessageItem fromNet = h.Add(objectId: remoteObject);

        h.Adapter.Open(fromDisk.MessageId);
        await h.Adapter.Viewer.CopyImageCommand.ExecuteAsync(null).ConfigureAwait(true);
        h.Adapter.Viewer.SelectPhotoById(fromNet.MessageId);
        await h.Adapter.Viewer.CopyImageCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal([diskBytes, netBytes], h.Copied);
        _ = await h.Session.Objects.DidNotReceive().DownloadObjectBytesAsync(cachedObject, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Download_UnknownMessage_ReturnsNull()
    {
        Harness h = new();
        ChatMessageItem msg = h.Add();
        h.Adapter.Open(msg.MessageId);
        _ = h.Messages.Remove(msg);
        h.Adapter.Viewer.SelectedPhoto!.ImageBytes = null;

        await h.Adapter.Viewer.CopyImageCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Empty(h.Copied);
    }

    [Fact]
    public async Task ToggleLike_Ok_InvokesReactionsToggledAndReturnsTheThumbsUpSummary()
    {
        Harness h = new();
        ChatMessageItem msg = h.Add();
        IReadOnlyList<ReactionSummaryItem> updated = [new ReactionSummaryItem("❤", 5, false), new ReactionSummaryItem("👍", 4, true)];
        _ = h.Session.Reactions.ToggleReactionAsync(s_roomId, msg.MessageId, "👍", Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, updated)));
        h.Adapter.Open(msg.MessageId);

        await h.Adapter.Viewer.ToggleLikeCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(4, h.Adapter.Viewer.SelectedPhoto!.LikeCount);
        Assert.True(h.Adapter.Viewer.SelectedPhoto.LikedByMe);
        (Guid id, IReadOnlyList<ReactionSummaryItem> got) = Assert.Single(h.Toggled);
        Assert.Equal(msg.MessageId, id);
        Assert.Same(updated, got);
    }

    [Fact]
    public async Task ToggleLike_WithoutThumbsUpInTheResult_ReturnsZeroAndFalse()
    {
        Harness h = new();
        ChatMessageItem msg = h.Add(reactions: [new ReactionSummaryItem("👍", 1, true)]);
        IReadOnlyList<ReactionSummaryItem> updated = [new ReactionSummaryItem("❤", 5, true)];
        _ = h.Session.Reactions.ToggleReactionAsync(s_roomId, msg.MessageId, "👍", Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, updated)));
        h.Adapter.Open(msg.MessageId);

        await h.Adapter.Viewer.ToggleLikeCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(0, h.Adapter.Viewer.SelectedPhoto!.LikeCount);
        Assert.False(h.Adapter.Viewer.SelectedPhoto.LikedByMe);
        _ = Assert.Single(h.Toggled);
    }

    [Fact]
    public void Share_FindsTheMessageInTheActiveRoomAndInvokesTheCallback()
    {
        Harness h = new();
        ChatMessageItem msg = h.Add();
        h.Adapter.Open(msg.MessageId);

        h.Adapter.Viewer.SharePhotoCommand.Execute(null);
        Assert.Same(msg, Assert.Single(h.Shared));

        h.Messages.Clear();
        h.Adapter.Viewer.SharePhotoCommand.Execute(null);
        _ = Assert.Single(h.Shared);
    }

    [Fact]
    public async Task Copy_WithoutWriterOrWithEmptyBytes_DoesNotCallTheWriter()
    {
        Harness noWriter = new(withWriter: false);
        ChatMessageItem a = noWriter.Add(bytes: [1]);
        noWriter.Adapter.Open(a.MessageId);
        await noWriter.Adapter.Viewer.CopyImageCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Empty(noWriter.Copied);

        Harness empty = new();
        ChatMessageItem b = empty.Add(objectId: Guid.Empty);
        empty.Adapter.Open(b.MessageId);
        await empty.Adapter.Viewer.CopyImageCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Empty(empty.Copied);
    }

    [Fact]
    public async Task Copy_Bytes_CallsTheWriter()
    {
        Harness h = new();
        byte[] bytes = [4, 5, 6];
        ChatMessageItem msg = h.Add(bytes: bytes);
        h.Adapter.Open(msg.MessageId);

        await h.Adapter.Viewer.CopyImageCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(bytes, Assert.Single(h.Copied));
    }

    [Theory]
    [InlineData("cached")]
    [InlineData("download")]
    [InlineData("nothing")]
    public async Task Save_UsesCachedBytesWithoutDownload_ElseDownloadsAndSaves_ElseSavesNothing(string mode)
    {
        Harness h = new();
        Guid objectId = Guid.NewGuid();
        byte[] bytes = [1, 2];
        ChatMessageItem msg = h.Add(objectId: objectId, bytes: mode == "cached" ? bytes : null);
        if (mode == "download")
        {
            _ = h.Session.Objects.TryReadCachedObjectBytesAsync(objectId, Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>(null));
            _ = h.Session.Objects.DownloadObjectBytesAsync(objectId, Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>(bytes));
        }

        h.Adapter.Open(msg.MessageId);
        await h.Adapter.Viewer.SaveImageCommand.ExecuteAsync(null).ConfigureAwait(true);

        if (mode == "nothing")
        {
            _ = await h.Picker.DidNotReceiveWithAnyArgs().SaveFileAsync(default!, default!, default).ConfigureAwait(true);
        }
        else
        {
            _ = await h.Picker.Received(1).SaveFileAsync("a.png", Arg.Is<byte[]>(b => b.Length == 2), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }

        if (mode == "cached")
        {
            _ = await h.Session.Objects.DidNotReceiveWithAnyArgs().DownloadObjectBytesAsync(default, default).ConfigureAwait(true);
        }
    }
}
