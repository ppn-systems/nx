// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Xunit;

namespace Nx.UI.Tests.SharedMedia;

/// <summary>Behaviour of the media storage panel multi-select mode and its bulk actions.</summary>
public sealed class SharedMediaMultiSelectTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000f0ff");
    private static readonly Guid s_otherRoomId = Guid.Parse("01930000-0000-7000-8000-00000000f0fe");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_showcaseRoom = Guid.Parse("01930000-0000-7000-8000-000000001001");

    private sealed class Fixture
    {
        private readonly List<ChatMessageItem> _messages;

        public Fixture()
        {
            _messages =
            [
                Msg(1, string.Empty, Att("a.png", "image/png", true)),
                Msg(2, string.Empty, Att("b.png", "image/png", true)),
                Msg(3, string.Empty, Att("rep-one.pdf", "application/pdf", false)),
                Msg(4, string.Empty, Att("rep-two.pdf", "application/pdf", false)),
                Msg(5, "xem https://tai-lieu.vn/a", Att("both.pdf", "application/pdf", false)),
            ];
            this.Vm = new RoomSharedMediaViewModel(
                new LocalizationService(),
                new FakeTimeProvider(s_now),
                id => id == s_roomId || id == s_otherRoomId ? _messages : null,
                _ => { },
                (o, f) => { this.Downloads.Add((o, f)); return Task.FromResult(true); },
                _ => { },
                _ => { },
                () => this.Blocked,
                new SharedMediaItemActions(new LocalizationService(), deleteForMe: this.Deletes.Add));
            this.Vm.Rebuild(s_roomId);
        }

        public RoomSharedMediaViewModel Vm { get; }

        public List<Guid> Deletes { get; } = [];

        public List<(Guid ObjectId, string FileName)> Downloads { get; } = [];

        public bool Blocked { get; set; }

        public SharedMediaEntryViewModel File(string name) => this.Vm.Files.Single(e => e.FileName == name);

        public SharedMediaEntryViewModel Link => this.Vm.Links.Single();

        public void Select(params SharedMediaEntryViewModel[] entries)
        {
            this.Vm.EnterSelectionCommand.Execute(null);
            foreach (SharedMediaEntryViewModel e in entries)
            {
                e.ToggleSelectionCommand.Execute(null);
            }
        }

        private static ChatAttachmentPreview Att(string name, string type, bool image)
            => new() { ObjectId = Guid.NewGuid(), FileName = name, ContentType = type, IsImage = image, ImageBytes = image ? [1] : null, FileSizeLabel = "1 KB", PreviewTitle = name, PreviewSummary = string.Empty };

        private static ChatMessageItem Msg(int seq, string body, ChatAttachmentPreview? att)
            => new()
            {
                MessageId = Guid.NewGuid(),
                RoomId = s_roomId,
                RoomSeq = seq,
                SenderId = Guid.NewGuid(),
                SenderName = "Lan",
                Body = body,
                Attachment = att,
                CreatedAtUtc = s_now.AddMinutes(-seq),
            };
    }

    [Fact]
    public void SelectDeselect_TogglesCountAndKeys()
    {
        Fixture f = new();
        SharedMediaEntryViewModel a = f.File("rep-one.pdf");
        SharedMediaEntryViewModel b = f.File("rep-two.pdf");
        f.Select(a, b);

        Assert.True(f.Vm.IsSelecting);
        Assert.Equal(2, f.Vm.SelectedCount);
        Assert.NotEqual(0, f.Vm.SelectedCount);
        Assert.Equal("Đã chọn 2", f.Vm.SelectedCountText);

        a.ToggleSelectionCommand.Execute(null);
        Assert.False(a.IsSelected);
        Assert.Equal(1, f.Vm.SelectedCount);

        f.Vm.ExitSelectionCommand.Execute(null);
        Assert.False(f.Vm.IsSelecting);
        Assert.Equal(0, f.Vm.SelectedCount);
        Assert.All(f.Vm.PhotosVideos.Concat(f.Vm.Files).Concat(f.Vm.Links), e => Assert.False(e.IsSelected));
    }

    [Fact]
    public async Task TabChange_ClearsSelection()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
#pragma warning disable CA2000 // disposed below.
        ShowcaseWorkspaceSession session = new(time);
#pragma warning restore CA2000
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SelectRoomAsync(s_showcaseRoom).ConfigureAwait(true);

                // Positive control: opening a tab while not selecting changes nothing.
                vm.Room.DetailsDrawer.OpenFilesCommand.Execute(null);
                Assert.False(vm.MessageTimeline.SharedMedia.IsSelecting);
                Assert.Equal(0, vm.MessageTimeline.SharedMedia.SelectedCount);

                // Staying on the same tab keeps the selection.
                vm.MessageTimeline.SharedMedia.EnterSelectionCommand.Execute(null);
                vm.MessageTimeline.SharedMedia.Files[0].ToggleSelectionCommand.Execute(null);
                vm.Room.DetailsDrawer.OpenFilesCommand.Execute(null);
                Assert.True(vm.MessageTimeline.SharedMedia.IsSelecting);
                Assert.Equal(1, vm.MessageTimeline.SharedMedia.SelectedCount);

                // Changing tab clears it.
                vm.Room.DetailsDrawer.OpenLinksCommand.Execute(null);
                Assert.False(vm.MessageTimeline.SharedMedia.IsSelecting);
                Assert.Equal(0, vm.MessageTimeline.SharedMedia.SelectedCount);
            }
        }
    }

    [Fact]
    public void Rebuild_KeepsSelectionByKey_AndClearsOnRoomChange()
    {
        Fixture f = new();
        SharedMediaEntryViewModel old = f.File("rep-one.pdf");
        f.Select(old);

        f.Vm.Rebuild(s_roomId);
        SharedMediaEntryViewModel fresh = f.File("rep-one.pdf");
        Assert.NotSame(old, fresh);
        Assert.True(fresh.IsSelected);
        Assert.Equal(1, f.Vm.SelectedCount);
        Assert.True(f.Vm.IsSelecting);

        f.Vm.Rebuild(s_otherRoomId);
        Assert.False(f.Vm.IsSelecting);
        Assert.Equal(0, f.Vm.SelectedCount);
        Assert.All(f.Vm.Files, e => Assert.False(e.IsSelected));
    }

    [Fact]
    public void FilteredOutRows_AreNotCountedOrActedOn()
    {
        Fixture f = new();
        SharedMediaEntryViewModel one = f.File("rep-one.pdf");
        SharedMediaEntryViewModel two = f.File("rep-two.pdf");
        f.Select(one, two);
        Assert.Equal(2, f.Vm.SelectedCount);

        f.Vm.FilesTab.Query = "one";
        Assert.Equal(1, f.Vm.SelectedCount);

        // Positive control: clearing the filter brings the hidden row back before any action ran.
        f.Vm.FilesTab.Query = string.Empty;
        Assert.Equal(2, f.Vm.SelectedCount);

        f.Vm.FilesTab.Query = "one";
        f.Vm.BulkDeleteForMeCommand.Execute(null);
        Assert.Equal([one.MessageId], f.Deletes);
        Assert.DoesNotContain(two.MessageId, f.Deletes);
    }

    [Fact]
    public async Task BulkDownload_NotBlocked_DownloadsEachAttachmentOnce_SkipsLinks()
    {
        Fixture f = new();
        SharedMediaEntryViewModel one = f.File("rep-one.pdf");
        SharedMediaEntryViewModel two = f.File("rep-two.pdf");
        f.Select(one, two, f.Link);
        Assert.True(f.Vm.CanBulkDownload);

        await f.Vm.BulkDownloadCommand.ExecuteAsync(null);

        Assert.Equal([(two.ObjectId, "rep-two.pdf"), (one.ObjectId, "rep-one.pdf")], f.Downloads);
        Assert.DoesNotContain(f.Downloads, d => d.ObjectId == Guid.Empty);
        Assert.False(f.Vm.IsSelecting);
    }

    [Fact]
    public async Task BulkDownload_Blocked_DoesNotInvokeTheDownloadDelegate()
    {
        Fixture f = new();
        SharedMediaEntryViewModel one = f.File("rep-one.pdf");
        SharedMediaEntryViewModel two = f.File("rep-two.pdf");
        f.Select(one, two, f.Link);

        f.Blocked = true;
        f.Vm.NotifySharingBlockedChanged();
        Assert.False(f.Vm.CanBulkDownload);
        await f.Vm.BulkDownloadCommand.ExecuteAsync(null);
        Assert.Empty(f.Downloads);

        // Guard-bypass probe: flag flips after selecting, without any notification.
        Fixture g = new();
        g.Select(g.File("rep-one.pdf"), g.File("rep-two.pdf"));
        g.Blocked = true;
        await g.Vm.BulkDownloadCommand.ExecuteAsync(null);
        Assert.Empty(g.Downloads);

        // Positive control: once unblocked the delegate is reachable.
        Fixture h = new();
        h.Select(h.File("rep-one.pdf"), h.File("rep-two.pdf"));
        await h.Vm.BulkDownloadCommand.ExecuteAsync(null);
        Assert.Equal(2, h.Downloads.Count);
    }

    [Fact]
    public void BulkDelete_CallsDeleteOncePerDistinctMessage()
    {
        Fixture f = new();
        SharedMediaEntryViewModel both = f.File("both.pdf");
        SharedMediaEntryViewModel link = f.Link;
        Assert.Equal(both.MessageId, link.MessageId);
        SharedMediaEntryViewModel other = f.File("rep-one.pdf");
        f.Blocked = true;
        f.Vm.NotifySharingBlockedChanged();
        f.Select(both, link, other);
        Assert.Equal(3, f.Vm.SelectedCount);
        Assert.True(f.Vm.CanBulkDeleteForMe);

        f.Vm.BulkDeleteForMeCommand.Execute(null);

        Assert.Equal(2, f.Deletes.Count);
        Assert.Equal(1, f.Deletes.Count(id => id == both.MessageId));
        Assert.Equal(1, f.Deletes.Count(id => id == other.MessageId));
        Assert.False(f.Vm.IsSelecting);
        Assert.Equal(0, f.Vm.SelectedCount);
    }

    [Fact]
    public async Task Workspace_BulkDownload_BlockedRoom_NeverReachesTheFilePicker()
    {
        int blockedSaves = await SavesAfterBulkDownloadAsync(block: true);
        int openSaves = await SavesAfterBulkDownloadAsync(block: false);

        Assert.Equal(0, blockedSaves);
        Assert.Equal(1, openSaves);
    }

    private static async Task<int> SavesAfterBulkDownloadAsync(bool block)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
        InMemoryFilePickerService picker = new();

        // The seeded PDF has no stored object, so send a real file whose row downloads for real.
        picker.NextFiles.Add(new PickedMediaFile { FileName = "gui-di.pdf", ContentType = "application/pdf", Data = new byte[256], ImageWidth = 10, ImageHeight = 10 });
#pragma warning disable CA2000 // disposed below.
        ShowcaseWorkspaceSession session = new(time);
#pragma warning restore CA2000
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), picker, time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SelectRoomAsync(s_showcaseRoom).ConfigureAwait(true);
                await vm.MessageComposer.Attachments.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);
                await vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
                vm.MessageTimeline.SharedMedia.Rebuild(s_showcaseRoom);
                if (block)
                {
                    vm.Room.CanManageActiveRoom = true;
                    await vm.Room.RoomActions.SharingBlocked.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
                    Assert.True(vm.Room.IsActiveRoomSharingBlocked);
                }

                SharedMediaEntryViewModel pdf = vm.MessageTimeline.SharedMedia.Files.Single(e => e.FileName == "gui-di.pdf");
                vm.MessageTimeline.SharedMedia.EnterSelectionCommand.Execute(null);
                pdf.ToggleSelectionCommand.Execute(null);
                await vm.MessageTimeline.SharedMedia.BulkDownloadCommand.ExecuteAsync(null).ConfigureAwait(true);
                return picker.SavedFiles.Count;
            }
        }
    }
}
